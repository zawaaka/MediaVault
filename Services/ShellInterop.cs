using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace MediaVault.Services;

/// <summary>COM/Win32-обёртка над IShellItemImageFactory.</summary>
internal static class ShellInterop
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int Width; public int Height; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hBitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? factory);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    /// <summary>Вызывать из STA-потока. Возвращает замороженный битмап или null.</summary>
    public static BitmapSource? GetThumbnail(string path, int size)
    {
        var iid = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory) != 0 || factory is null)
            return null;

        var hBitmap = IntPtr.Zero;
        try
        {
            // 0 = SIIGBF_RESIZETOFIT: эскиз, а если его нет — значок типа файла.
            var hr = factory.GetImage(new SIZE { Width = size, Height = size }, 0, out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero) return null;

            var interop = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var copy = new CachedBitmap(interop, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            copy.Freeze();
            return copy;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            Marshal.ReleaseComObject(factory);
        }
    }
}
