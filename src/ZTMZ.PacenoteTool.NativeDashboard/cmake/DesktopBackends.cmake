# One shipping backend set for the Windows desktop hosts and the Proton bundle.
# Load with cmake -C so an existing incremental build cannot retain a subset.
set(ZTMZ_RENDER_BACKENDS "dx9;dx10;dx11;dx12;vulkan" CACHE STRING
    "Native graphics adapters included in desktop releases" FORCE)
