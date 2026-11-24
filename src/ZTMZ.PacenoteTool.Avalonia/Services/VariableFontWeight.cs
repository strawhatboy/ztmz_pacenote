using System.Runtime.InteropServices;
using HarfBuzzSharp;

namespace ZTMZ.PacenoteTool.Avalonia.Services;

internal static class VariableFontWeight
{
    // HarfBuzzSharp ships the subset API in its native library but has no managed bindings for it.
    private const string Library = "libHarfBuzzSharp";
    private const uint WeightAxis = 0x77676874; // OpenType 'wght'

    internal static MemoryStream Create(Face source, int weight)
    {
        var input = hb_subset_input_create_or_fail();
        if (input == 0)
            throw new OutOfMemoryException();

        nint face = 0;
        nint blob = 0;
        try
        {
            hb_subset_input_keep_everything(input);
            if (hb_subset_input_pin_axis_location(input, source.Handle, WeightAxis, weight) == 0 ||
                (face = hb_subset_or_fail(source.Handle, input)) == 0)
                throw new InvalidDataException($"Could not instantiate font weight {weight}.");

            blob = hb_face_reference_blob(face);
            var data = hb_blob_get_data(blob, out var size);
            if (data == 0 || size == 0)
                throw new InvalidDataException("HarfBuzz produced an empty font.");

            var bytes = new byte[checked((int)size)];
            Marshal.Copy(data, bytes, 0, bytes.Length);
            return new MemoryStream(bytes, writable: false);
        }
        finally
        {
            if (blob != 0) hb_blob_destroy(blob);
            if (face != 0) hb_face_destroy(face);
            hb_subset_input_destroy(input);
            GC.KeepAlive(source);
        }
    }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint hb_subset_input_create_or_fail();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void hb_subset_input_destroy(nint input);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void hb_subset_input_keep_everything(nint input);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int hb_subset_input_pin_axis_location(nint input, nint face, uint axis, float value);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint hb_subset_or_fail(nint face, nint input);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint hb_face_reference_blob(nint face);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint hb_blob_get_data(nint blob, out uint length);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void hb_blob_destroy(nint blob);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void hb_face_destroy(nint face);
}
