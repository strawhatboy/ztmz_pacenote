#if !WINDOWS
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Avalonia.Services;

internal readonly record struct LinuxGameWindowTarget(uint Window, PixelRect Bounds);

/// <summary>Reads the focused game's client bounds without changing focus or window state.</summary>
internal sealed class LinuxGameWindowTracker : IDisposable
{
    // A separate XCB connection gives checked replies when a window disappears
    // between queries, without replacing Avalonia's process-wide Xlib error handler.
    private IntPtr _connection;
    private readonly uint _root;
    private readonly Dictionary<string, uint> _atoms = new();

    public LinuxGameWindowTracker()
    {
        _connection = xcb_connect(null, out var screen);
        if (_connection == IntPtr.Zero || xcb_connection_has_error(_connection) != 0)
        {
            Dispose();
            return;
        }
        var iterator = xcb_setup_roots_iterator(xcb_get_setup(_connection));
        for (var i = 0; i < screen && iterator.Remaining > 0; i++) xcb_screen_next(ref iterator);
        if (iterator.Remaining > 0) _root = unchecked((uint)Marshal.ReadInt32(iterator.Data));
    }

    public LinuxGameWindowTarget? GetForegroundWindow(IGame game, int processId, uint excludedWindow = 0)
    {
        if (_connection == IntPtr.Zero || _root == 0 || xcb_connection_has_error(_connection) != 0) return null;
        var window = ReadCardinal(_root, "_NET_ACTIVE_WINDOW");
        if (window == 0)
        {
            var pointer = xcb_get_input_focus_reply(_connection, xcb_get_input_focus(_connection), out var error);
            using var reply = new Reply(pointer, error);
            if (reply.Pointer != IntPtr.Zero) window = unchecked((uint)Marshal.ReadInt32(reply.Pointer, 8));
        }

        for (var depth = 0; depth < 8 && window > 1 && window != _root; depth++)
        {
            if (window == excludedWindow) return null;
            var pid = ReadCardinal(window, "_NET_WM_PID");
            var windowClass = Encoding.UTF8.GetString(ReadProperty(window, "WM_CLASS", 8));
            string? executable = null;
            if (pid != 0 && pid != processId)
            {
                try { executable = File.ReadAllText($"/proc/{pid}/comm").Trim(); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (Matches(game.Executable, (game as ISteamGameIdentity)?.SteamApplicationId,
                    processId, pid, windowClass, executable))
            {
                return ReadBounds(window) is { } bounds ? new LinuxGameWindowTarget(window, bounds) : null;
            }
            // Input focus may be a child rather than the WM's top-level client.
            var pointer = xcb_query_tree_reply(_connection, xcb_query_tree(_connection, window), out var error);
            using var reply = new Reply(pointer, error);
            if (reply.Pointer == IntPtr.Zero) break;
            window = unchecked((uint)Marshal.ReadInt32(reply.Pointer, 12));
        }
        return null;
    }

    internal static bool Matches(string executable, uint? steamId, int processId, uint windowPid,
        string windowClass, string? processName)
    {
        if (processId > 0 && windowPid == processId) return true;
        if (steamId.HasValue && windowClass.Split('\0').Any(value =>
                value.Equals($"steam_app_{steamId.Value}", StringComparison.OrdinalIgnoreCase))) return true;
        static string Normalize(string value) => Path.GetFileNameWithoutExtension(value.Replace('\\', '/'));
        return !string.IsNullOrEmpty(processName) && !string.IsNullOrEmpty(executable) &&
            Normalize(processName).Equals(Normalize(executable), StringComparison.OrdinalIgnoreCase);
    }

    private PixelRect? ReadBounds(uint window)
    {
        var pointer = xcb_get_window_attributes_reply(_connection,
            xcb_get_window_attributes(_connection, window), out var error);
        using var attributes = new Reply(pointer, error);
        // xcb_get_window_attributes_reply_t.map_state: XCB_MAP_STATE_VIEWABLE = 2.
        if (attributes.Pointer == IntPtr.Zero || Marshal.ReadByte(attributes.Pointer, 26) != 2) return null;
        pointer = xcb_get_geometry_reply(_connection, xcb_get_geometry(_connection, window), out error);
        using var geometry = new Reply(pointer, error);
        if (geometry.Pointer == IntPtr.Zero) return null;
        var width = unchecked((ushort)Marshal.ReadInt16(geometry.Pointer, 16));
        var height = unchecked((ushort)Marshal.ReadInt16(geometry.Pointer, 18));
        if (width == 0 || height == 0) return null;
        pointer = xcb_translate_coordinates_reply(_connection,
            xcb_translate_coordinates(_connection, window, _root, 0, 0), out error);
        using var translated = new Reply(pointer, error);
        if (translated.Pointer == IntPtr.Zero || Marshal.ReadByte(translated.Pointer, 1) == 0) return null;
        return new PixelRect(Marshal.ReadInt16(translated.Pointer, 12), Marshal.ReadInt16(translated.Pointer, 14), width, height);
    }

    private uint ReadCardinal(uint window, string name)
    {
        var bytes = ReadProperty(window, name, 32);
        return bytes.Length >= 4 ? BitConverter.ToUInt32(bytes) : 0;
    }

    private byte[] ReadProperty(uint window, string name, byte format)
    {
        if (!_atoms.TryGetValue(name, out var atom))
        {
            var atomPointer = xcb_intern_atom_reply(_connection,
                xcb_intern_atom(_connection, 0, (ushort)name.Length, name), out var atomError);
            using var atomReply = new Reply(atomPointer, atomError);
            if (atomReply.Pointer == IntPtr.Zero) return [];
            atom = unchecked((uint)Marshal.ReadInt32(atomReply.Pointer, 8));
            _atoms[name] = atom;
        }
        var pointer = xcb_get_property_reply(_connection,
            xcb_get_property(_connection, 0, window, atom, 0, 0, 1024), out var error);
        using var reply = new Reply(pointer, error);
        if (reply.Pointer == IntPtr.Zero || Marshal.ReadByte(reply.Pointer, 1) != format) return [];
        var length = xcb_get_property_value_length(reply.Pointer);
        if (length <= 0 || length > 4096) return [];
        var bytes = new byte[length];
        Marshal.Copy(xcb_get_property_value(reply.Pointer), bytes, 0, length);
        return bytes;
    }

    public void Dispose()
    {
        if (_connection != IntPtr.Zero) xcb_disconnect(_connection);
        _connection = IntPtr.Zero;
    }

    private sealed class Reply(IntPtr pointer, IntPtr error) : IDisposable
    {
        public IntPtr Pointer => error == IntPtr.Zero ? pointer : IntPtr.Zero;
        public void Dispose() { if (pointer != IntPtr.Zero) free(pointer); if (error != IntPtr.Zero) free(error); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenIterator { public IntPtr Data; public int Remaining, Index; }

    private const string Xcb = "libxcb.so.1";
    [DllImport(Xcb)] private static extern IntPtr xcb_connect(string? display, out int screen);
    [DllImport(Xcb)] private static extern int xcb_connection_has_error(IntPtr connection);
    [DllImport(Xcb)] private static extern void xcb_disconnect(IntPtr connection);
    [DllImport(Xcb)] private static extern IntPtr xcb_get_setup(IntPtr connection);
    [DllImport(Xcb)] private static extern ScreenIterator xcb_setup_roots_iterator(IntPtr setup);
    [DllImport(Xcb)] private static extern void xcb_screen_next(ref ScreenIterator iterator);
    [DllImport(Xcb)] private static extern uint xcb_intern_atom(IntPtr connection, byte onlyIfExists, ushort length, string name);
    [DllImport(Xcb)] private static extern IntPtr xcb_intern_atom_reply(IntPtr connection, uint cookie, out IntPtr error);
    [DllImport(Xcb)] private static extern uint xcb_get_property(IntPtr connection, byte delete, uint window, uint property, uint type, uint offset, uint length);
    [DllImport(Xcb)] private static extern IntPtr xcb_get_property_reply(IntPtr connection, uint cookie, out IntPtr error);
    [DllImport(Xcb)] private static extern int xcb_get_property_value_length(IntPtr reply);
    [DllImport(Xcb)] private static extern IntPtr xcb_get_property_value(IntPtr reply);
    [DllImport(Xcb)] private static extern uint xcb_get_input_focus(IntPtr connection);
    [DllImport(Xcb)] private static extern IntPtr xcb_get_input_focus_reply(IntPtr connection, uint cookie, out IntPtr error);
    [DllImport(Xcb)] private static extern uint xcb_query_tree(IntPtr connection, uint window);
    [DllImport(Xcb)] private static extern IntPtr xcb_query_tree_reply(IntPtr connection, uint cookie, out IntPtr error);
    [DllImport(Xcb)] private static extern uint xcb_get_window_attributes(IntPtr connection, uint window);
    [DllImport(Xcb)] private static extern IntPtr xcb_get_window_attributes_reply(IntPtr connection, uint cookie, out IntPtr error);
    [DllImport(Xcb)] private static extern uint xcb_get_geometry(IntPtr connection, uint window);
    [DllImport(Xcb)] private static extern IntPtr xcb_get_geometry_reply(IntPtr connection, uint cookie, out IntPtr error);
    [DllImport(Xcb)] private static extern uint xcb_translate_coordinates(IntPtr connection, uint source, uint destination, short x, short y);
    [DllImport(Xcb)] private static extern IntPtr xcb_translate_coordinates_reply(IntPtr connection, uint cookie, out IntPtr error);
    [DllImport("libc.so.6")] private static extern void free(IntPtr pointer);
}
#endif
