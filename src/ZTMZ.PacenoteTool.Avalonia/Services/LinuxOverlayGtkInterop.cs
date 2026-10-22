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

    public static void ConfigureProcessEnvironment()
    {
        // WebKit's accelerated surface is not captured by GtkOffscreenWindow.
        // Respect an explicit override, and leave the WPE rendering path alone.
        const string setting = "WEBKIT_DISABLE_COMPOSITING_MODE";
        if (Environment.GetEnvironmentVariable(setting) == null)
        {
            Environment.SetEnvironmentVariable(setting, "1");
        }
    }

    public static void Configure(IPlatformHandle? handle)
    {
        if (handle is not IGtkWebViewPlatformHandle gtk || gtk.WebKitWebView == IntPtr.Zero)
        {
            return;
        }

        // GTK runs on its own GLib thread. Retain the widget until that thread
        // has applied the settings, even if the overlay closes in the meantime.
        var widget = g_object_ref(gtk.WebKitWebView);
        if (g_idle_add_full(0, ApplyCallback, widget, ReleaseCallback) == 0)
        {
            g_object_unref(widget);
            Logger.Warn("Could not schedule the Linux overlay's transparent background.");
        }
    }

    private static int ApplyTransparentBackground(IntPtr widget)
    {
        try
        {
            // WebView 12.1.1's GTK adapter ignores NativeWebView.Background.
            // Both WebKit and its offscreen GTK parent must have zero alpha.
            var transparent = new GdkRgba();
            webkit_web_view_set_background_color(widget, ref transparent);
            gtk_widget_override_background_color(
                gtk_widget_get_toplevel(widget), 0, ref transparent);
        }
        catch (Exception error)
        {
            Logger.Error(error, "Could not configure the Linux overlay's transparent background.");
        }
        return 0; // Remove the one-shot GLib source; ReleaseCallback releases the widget.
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

    [DllImport("libglib-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern uint g_idle_add_full(int priority, SourceCallback callback, IntPtr data, DestroyCallback notify);

    [DllImport("libgobject-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr g_object_ref(IntPtr instance);

    [DllImport("libgobject-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void g_object_unref(IntPtr instance);

    [DllImport("libwebkit2gtk-4.1.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void webkit_web_view_set_background_color(IntPtr webView, ref GdkRgba color);

    [DllImport("libgtk-3.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr gtk_widget_get_toplevel(IntPtr widget);

    [DllImport("libgtk-3.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void gtk_widget_override_background_color(IntPtr widget, int state, ref GdkRgba color);
}
#endif
