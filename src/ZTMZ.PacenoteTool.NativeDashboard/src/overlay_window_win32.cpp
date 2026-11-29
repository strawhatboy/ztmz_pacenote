#include "transport.hpp"
#include "graphics/render_session.hpp"
#include "graphics/dx11/backend.hpp"
#include <windows.h>
#include <dcomp.h>
#include <dxgi1_2.h>
#include <wrl/client.h>
#include <chrono>
#include <iostream>
#include <stdexcept>
#include <thread>

namespace {
using Microsoft::WRL::ComPtr;

void check(HRESULT result, const char* message) {
    if (FAILED(result)) throw std::runtime_error(message);
}

LRESULT CALLBACK overlayProcedure(HWND window, UINT message, WPARAM wParam, LPARAM lParam) {
    if (message == WM_NCHITTEST) return HTTRANSPARENT;
    if (message == WM_MOUSEACTIVATE) return MA_NOACTIVATE;
    return DefWindowProcW(window, message, wParam, lParam);
}
}

void runOverlayWindow(unsigned short port, HWND game, DWORD parentId, bool topMost, unsigned fps) {
    auto instance = GetModuleHandleW(nullptr);
    WNDCLASSW windowClass{};
    windowClass.hInstance = instance;
    windowClass.lpfnWndProc = overlayProcedure;
    windowClass.lpszClassName = L"ZtmzStandaloneDashboard";
    if (!RegisterClassW(&windowClass)) throw std::runtime_error("Cannot register the dashboard window");

    const auto windowFlags = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT
        | WS_EX_LAYERED | WS_EX_NOREDIRECTIONBITMAP;
    HWND window = CreateWindowExW(windowFlags, windowClass.lpszClassName, L"ZTMZ Pacenote Overlay",
        WS_POPUP, 0, 0, 1, 1, nullptr, nullptr, instance, nullptr);
    if (!window) throw std::runtime_error("Cannot create the dashboard window");
    struct WindowLifetime {
        HWND window;
        ~WindowLifetime() { DestroyWindow(window); }
    } windowLifetime{window};
    if (!SetLayeredWindowAttributes(window, 0, 255, LWA_ALPHA))
        throw std::runtime_error("Cannot enable the dashboard window's click-through layer");
    HANDLE parent = OpenProcess(SYNCHRONIZE, FALSE, parentId);
    if (!parent) throw std::runtime_error("Cannot monitor the dashboard host");
    struct HandleLifetime {
        HANDLE handle;
        ~HandleLifetime() { CloseHandle(handle); }
    } parentLifetime{parent};

    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    HRESULT deviceResult = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
        nullptr, 0, D3D11_SDK_VERSION, &device, nullptr, &context);
    if (FAILED(deviceResult))
        deviceResult = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_WARP, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            nullptr, 0, D3D11_SDK_VERSION, &device, nullptr, &context);
    check(deviceResult, "Cannot create the dashboard graphics device");
    ComPtr<IDXGIDevice> dxgiDevice;
    ComPtr<IDXGIAdapter> adapter;
    ComPtr<IDXGIFactory2> factory;
    check(device.As(&dxgiDevice), "Cannot query the dashboard DXGI device");
    check(dxgiDevice->GetAdapter(&adapter), "Cannot query the dashboard graphics adapter");
    check(adapter->GetParent(IID_PPV_ARGS(&factory)), "Cannot query the dashboard swap-chain factory");

    DXGI_SWAP_CHAIN_DESC1 description{};
    description.Width = description.Height = 1;
    description.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
    description.SampleDesc.Count = 1;
    description.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    description.BufferCount = 2;
    description.Scaling = DXGI_SCALING_STRETCH;
    description.SwapEffect = DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
    description.AlphaMode = DXGI_ALPHA_MODE_PREMULTIPLIED;
    ComPtr<IDXGISwapChain1> swapChain;
    check(factory->CreateSwapChainForComposition(device.Get(), &description, nullptr, &swapChain),
        "Cannot create the transparent dashboard swap chain");
    ComPtr<IDCompositionDevice> composition;
    ComPtr<IDCompositionTarget> compositionTarget;
    ComPtr<IDCompositionVisual> visual;
    check(DCompositionCreateDevice(dxgiDevice.Get(), IID_PPV_ARGS(&composition)), "Cannot initialize dashboard composition");
    check(composition->CreateTargetForHwnd(window, TRUE, &compositionTarget), "Cannot bind dashboard composition to the window");
    check(composition->CreateVisual(&visual), "Cannot create the dashboard visual");
    check(visual->SetContent(swapChain.Get()), "Cannot assign the dashboard swap chain");
    check(compositionTarget->SetRoot(visual.Get()), "Cannot set the dashboard visual");
    check(composition->Commit(), "Cannot commit the dashboard composition tree");

    ztmz::RenderSession renderer(ztmz::createDx11Backend(device.Get(), context.Get()));
    ztmz::SharedScene shared;
    std::jthread network([&](std::stop_token stop) { ztmz::receive(stop, shared, port); });
    ComPtr<ID3D11RenderTargetView> renderTarget;
    RECT windowBounds{};
    DWORD gameId{};
    GetWindowThreadProcessId(game, &gameId);
    bool visible = false;
    auto previous = std::chrono::steady_clock::now();
    const auto interval = std::chrono::duration<double>(1.0 / fps);
    std::cout << "ready" << std::endl;

    while (WaitForSingleObject(parent, 0) == WAIT_TIMEOUT && IsWindow(game)) {
        auto now = std::chrono::steady_clock::now();
        MSG message{};
        while (PeekMessageW(&message, nullptr, 0, 0, PM_REMOVE)) {
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }

        ztmz::Scene scene;
        std::shared_ptr<const ztmz::ImageAssets> images;
        {
            std::lock_guard lock(shared.mutex);
            scene = shared.scene;
            images = shared.images;
        }
        DWORD foregroundId{};
        GetWindowThreadProcessId(GetForegroundWindow(), &foregroundId);
        RECT area{};
        POINT position{};
        bool draw = !scene.layers.empty() && IsWindowVisible(game) && !IsIconic(game)
            && (topMost || foregroundId == gameId) && GetClientRect(game, &area)
            && ClientToScreen(game, &position) && area.right > 0 && area.bottom > 0;
        if (!draw) {
            if (visible) {
                ShowWindow(window, SW_HIDE);
                visible = false;
                std::cout << "hidden" << std::endl;
            }
            Sleep(20);
            continue;
        }

        if (!renderTarget || windowBounds.right != area.right || windowBounds.bottom != area.bottom) {
            context->OMSetRenderTargets(0, nullptr, nullptr);
            renderTarget.Reset();
            renderer.invalidateDeviceObjects();
            check(swapChain->ResizeBuffers(0, area.right, area.bottom, DXGI_FORMAT_UNKNOWN, 0), "Cannot resize the dashboard surface");
            ComPtr<ID3D11Texture2D> buffer;
            check(swapChain->GetBuffer(0, IID_PPV_ARGS(&buffer)), "Cannot acquire the dashboard surface");
            check(device->CreateRenderTargetView(buffer.Get(), nullptr, &renderTarget), "Cannot create the dashboard render target");
        }
        if (!visible || position.x != windowBounds.left || position.y != windowBounds.top
            || area.right != windowBounds.right || area.bottom != windowBounds.bottom) {
            SetWindowPos(window, HWND_TOPMOST, position.x, position.y, area.right, area.bottom, SWP_NOACTIVATE);
            windowBounds = {position.x, position.y, area.right, area.bottom};
        }

        constexpr float clear[4]{};
        context->ClearRenderTargetView(renderTarget.Get(), clear);
        ztmz::Dx11Frame frame(renderTarget.Get());
        renderer.render({static_cast<unsigned>(area.right), static_cast<unsigned>(area.bottom),
            std::chrono::duration<float>(now - previous).count()}, frame, scene, *images);
        check(swapChain->Present(0, 0), "Cannot present the dashboard surface");
        previous = now;
        if (!visible) {
            ShowWindow(window, SW_SHOWNOACTIVATE);
            visible = true;
            std::cout << "visible" << std::endl;
        }
        std::this_thread::sleep_until(now + interval);
    }
}
