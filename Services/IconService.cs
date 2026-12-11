using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dock.Services;

/// <summary>
/// Extrai ícones em alta resolução (256px) para que o redimensionamento no dock
/// continue suave, sem serrilhado.
/// </summary>
public sealed class IconService
{
    private readonly Dictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public ImageSource? GetIcon(string? path, string? aumid = null, IntPtr windowFallback = default)
    {
        string key = !string.IsNullOrEmpty(aumid)
            ? "aumid:" + aumid
            : !string.IsNullOrEmpty(path)
                ? "path:" + path
                : "hwnd:" + windowFallback;

        if (_cache.TryGetValue(key, out ImageSource? cached)) return cached;

        ImageSource? icon = null;

        if (!string.IsNullOrEmpty(aumid))
            icon = FromShellItem("shell:AppsFolder\\" + aumid);

        if (icon == null && !string.IsNullOrEmpty(path))
        {
            icon = FromShellItem(path);

            if (icon == null && path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                var target = ShortcutResolver.Resolve(path).TargetPath;
                if (!string.IsNullOrEmpty(target) && File.Exists(target))
                    icon = FromShellItem(target);
            }

            if (icon == null)
                icon = FromFileIcon(path);
        }

        if (icon == null && windowFallback != IntPtr.Zero)
            icon = FromWindow(windowFallback);

        _cache[key] = icon;
        return icon;
    }

    private static ImageSource? FromShellItem(string parsingName)
    {
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            Guid iid = typeof(IShellItemImageFactory).GUID;
            int hr = SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out object? item);
            if (hr != 0 || item is not IShellItemImageFactory factory) return null;

            try
            {
                var size = new SIZE { cx = 256, cy = 256 };
                hr = factory.GetImage(size, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out hBitmap);
                if (hr != 0 || hBitmap == IntPtr.Zero) return null;

                var bitmap = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bitmap.Freeze();
                return bitmap;
            }
            finally
            {
                Marshal.ReleaseComObject(factory);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
        }
    }

    private static ImageSource? FromFileIcon(string path)
    {
        try
        {
            var info = new SHFILEINFO();
            uint flags = SHGFI_ICON | SHGFI_LARGEICON;
            uint attributes = 0;

            if (!File.Exists(path) && !Directory.Exists(path))
            {
                flags |= SHGFI_USEFILEATTRIBUTES;
                attributes = FILE_ATTRIBUTE_NORMAL;
            }

            IntPtr result = SHGetFileInfo(path, attributes, ref info,
                (uint)Marshal.SizeOf<SHFILEINFO>(), flags);

            if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;

            try
            {
                var bitmap = Imaging.CreateBitmapSourceFromHIcon(
                    info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bitmap.Freeze();
                return bitmap;
            }
            finally
            {
                DestroyIcon(info.hIcon);
            }
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? FromWindow(IntPtr hwnd)
    {
        try
        {
            IntPtr hIcon = Native.GetWindowIcon(hwnd);
            if (hIcon == IntPtr.Zero) return null;

            var bitmap = Imaging.CreateBitmapSourceFromHIcon(
                hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    // -----------------------------------------------------------------
    // COM / Win32
    // -----------------------------------------------------------------

    private const uint SIIGBF_BIGGERSIZEOK = 0x1;
    private const uint SIIGBF_ICONONLY = 0x4;

    private const uint SHGFI_ICON = 0x100;
    private const uint SHGFI_LARGEICON = 0x0;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x10;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x80;

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, uint flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out object? ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
