#if !WINDOWS
using System.Runtime.InteropServices;
using Avalonia.Platform;

namespace ZTMZ.PacenoteTool.Avalonia.Services;

/// <summary>Transparent rendering for the WebKitGTK fallback used without WPE.</summary>
internal static class LinuxOverlayGtkInterop
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private static readonly SourceCallback ApplyCallback = ApplyTransparentBackground;
    private static readonly DestroyCallback ReleaseCallback = g_object_unref;
    private static readonly DrawCallback ClearCallback = ClearFrame;
    private static readonly SourceCallback DrainCallback = CompleteDrain;
    private static readonly DestroyCallback ReleaseDrainCallback = data => GCHandle.FromIntPtr(data).Free();
    private static bool _gtkWasUsed;

    public static void ConfigureProcessEnvironment()
    {
        // WebKit's accelerated surface is not captured by GtkOffscreenWindow.
        // Respect an explicit override, and leave the WPE rendering path alone.
        const string setting = "WEBKIT_DISABLE_COMPOSITING_MODE";
        if (Environment.GetEnvironmentVariable(setting) == null)
        {
            Environment.SetEnvironmentVariable(setting, "1");
        }
        // .NET's Unix environment cache is separate from libc's environ,
        // which WebKit reads. Initialize both before GTK starts any WebViews.
        if (setenv(setting, Environment.GetEnvironmentVariable(setting)!, 1) != 0)
        {
            Logger.Warn("Could not configure WebKit's native compositing environment.");
        }
    }

    public static void Configure(IPlatformHandle? handle)
    {
        if (handle is not IGtkWebViewPlatformHandle gtk || gtk.WebKitWebView == IntPtr.Zero)
        {
            return;
        }

        _gtkWasUsed = true;

        // GTK runs on its own GLib thread. Retain the widget until that thread
        // has applied the settings, even if the overlay closes in the meantime.
        var widget = g_object_ref(gtk.WebKitWebView);
        if (g_idle_add_full(0, ApplyCallback, widget, ReleaseCallback) == 0)
        {
            g_object_unref(widget);
            Logger.Warn("Could not schedule the Linux overlay's transparent background.");
        }
    }

    public static Task DrainPendingCallbacksAsync(bool hasGtkWebView)
    {
        if (!_gtkWasUsed && !hasGtkWebView)
            return Task.CompletedTask;

        // WebView 12.1.1 queues GTK disposal without awaiting it. Run after
        // those callbacks, then let the caller drain the UI queue before exit.
        // This prevents WebViewDispatcher's async-void callbacks from posting
        // into a stopped dispatcher and terminating the process.
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = GCHandle.Alloc(completion);
        if (g_idle_add_full(300, DrainCallback, GCHandle.ToIntPtr(handle), ReleaseDrainCallback) == 0)
        {
            handle.Free();
            completion.SetException(new InvalidOperationException("Could not drain GTK WebView cleanup."));
        }
        return completion.Task;
    }

    private static int CompleteDrain(IntPtr data)
    {
        ((TaskCompletionSource)GCHandle.FromIntPtr(data).Target!).TrySetResult();
        return 0;
    }

    private static int ApplyTransparentBackground(IntPtr widget)
    {
        try
        {
            // WebView 12.1.1's GTK adapter ignores NativeWebView.Background.
            // Both WebKit and its offscreen GTK parent must have zero alpha.
            var transparent = new GdkRgba();
            // Keep this offscreen view entirely on WebKit's software path,
            // including resource creation and teardown (not only compositing).
            ConfigureWebKit(widget, ref transparent);
            var window = gtk_widget_get_toplevel(widget);
            gtk_widget_override_background_color(window, 0, ref transparent);
            // Painting a transparent background with OVER leaves old pixels
            // intact. Clear the damaged area before GTK paints this frame.
            g_signal_connect_data(window, "draw", ClearCallback, IntPtr.Zero, IntPtr.Zero, 0);
        }
        catch (Exception error)
        {
            Logger.Error(error, "Could not configure the Linux overlay's transparent background.");
        }
        return 0; // Remove the one-shot GLib source; ReleaseCallback releases the widget.
    }

    private static int ClearFrame(IntPtr widget, IntPtr cairo, IntPtr data)
    {
        cairo_save(cairo);
        cairo_set_operator(cairo, 0); // CAIRO_OPERATOR_CLEAR; honors the damage clip.
        cairo_paint(cairo);
        cairo_restore(cairo);
        return 0; // Continue GTK's normal child drawing.
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GdkRgba
    {
        public double Red, Green, Blue, Alpha;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SourceCallback(IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DestroyCallback(IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int DrawCallback(IntPtr widget, IntPtr cairo, IntPtr data);

    [DllImport("libgobject-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern nuint g_signal_connect_data(IntPtr instance, string signal, DrawCallback callback,
        IntPtr data, IntPtr destroy, int flags);

    [DllImport("libcairo.so.2", CallingConvention = CallingConvention.Cdecl)]
    private static extern void cairo_save(IntPtr cairo);

    [DllImport("libcairo.so.2", CallingConvention = CallingConvention.Cdecl)]
    private static extern void cairo_restore(IntPtr cairo);

    [DllImport("libcairo.so.2", CallingConvention = CallingConvention.Cdecl)]
    private static extern void cairo_set_operator(IntPtr cairo, int op);

    [DllImport("libcairo.so.2", CallingConvention = CallingConvention.Cdecl)]
    private static extern void cairo_paint(IntPtr cairo);

    [DllImport("libglib-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern uint g_idle_add_full(int priority, SourceCallback callback, IntPtr data, DestroyCallback notify);

    [DllImport("libc.so.6", CallingConvention = CallingConvention.Cdecl)]
    private static extern int setenv(string name, string value, int overwrite);

    [DllImport("libgobject-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr g_object_ref(IntPtr instance);

    [DllImport("libgobject-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void g_object_unref(IntPtr instance);

    private static void ConfigureWebKit(IntPtr widget, ref GdkRgba color)
    {
        // Match the WebKitGTK that owns this widget. Loading both versions can
        // bring incompatible libsoup versions into the same process.
        const int flags = 1 | 4; // RTLD_LAZY | RTLD_NOLOAD on Linux x64
        var library = dlopen("libwebkit2gtk-4.1.so.0", flags);
        if (library == IntPtr.Zero) library = dlopen("libwebkit2gtk-4.0.so.37", flags);
        if (library == IntPtr.Zero) throw new DllNotFoundException("No loaded WebKitGTK 4.1 or 4.0 library.");
        try
        {
            var getSettings = Marshal.GetDelegateForFunctionPointer<GetSettings>(
                NativeLibrary.GetExport(library, "webkit_web_view_get_settings"));
            var setPolicy = Marshal.GetDelegateForFunctionPointer<SetAccelerationPolicy>(
                NativeLibrary.GetExport(library, "webkit_settings_set_hardware_acceleration_policy"));
            var setBackground = Marshal.GetDelegateForFunctionPointer<SetBackground>(
                NativeLibrary.GetExport(library, "webkit_web_view_set_background_color"));
            setPolicy(getSettings(widget), 2);
            setBackground(widget, ref color);
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }

    [DllImport("libdl.so.2", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr dlopen(string name, int flags);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetSettings(IntPtr webView);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetAccelerationPolicy(IntPtr settings, int policy);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetBackground(IntPtr webView, ref GdkRgba color);

    [DllImport("libgtk-3.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr gtk_widget_get_toplevel(IntPtr widget);

    [DllImport("libgtk-3.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void gtk_widget_override_background_color(IntPtr widget, int state, ref GdkRgba color);
}
#endif
