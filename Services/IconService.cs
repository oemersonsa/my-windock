using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dock.Services;

/// <summary>
/// Extrai ícones em alta resolução (256 px) para que o redimensionamento no dock
/// continue suave. Também compõe o selo do perfil de navegadores Chromium.
/// </summary>
public sealed class IconService
{
    private readonly Dictionary<string, ImageSource> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _negativeCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ImageSource> _badgeCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    private const int BadgeSize = 256;

    public ImageSource? GetIcon(string? path, string? aumid = null, IntPtr windowFallback = default)
    {
        string key = !string.IsNullOrEmpty(aumid)
            ? "aumid:" + aumid
            : !string.IsNullOrEmpty(path)
                ? "path:" + path
                : "hwnd:" + windowFallback;

        lock (_gate)
        {
            if (_cache.TryGetValue(key, out ImageSource? cached)) return cached;
            if (_negativeCache.TryGetValue(key, out long retryAt) && Environment.TickCount64 < retryAt)
                return null;
        }

        ImageSource? icon = null;
        ShortcutInfo? shortcut = null;

        if (!string.IsNullOrEmpty(aumid))
            icon = FromAppsFolder(aumid);

        if (icon == null && !string.IsNullOrEmpty(path))
        {
            string trimmed = path.Trim().Trim('"');

            if (trimmed.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                shortcut = ShortcutResolver.Resolve(trimmed);

                // O próprio atalho carrega o ícone configurado pelo aplicativo,
                // inclusive atalhos de aplicativos da Microsoft Store.
                icon = FromShellItem(trimmed);
                if (icon == null)
                    icon = FromIconLocation(shortcut);
                if (icon == null && !string.IsNullOrEmpty(shortcut.TargetPath) &&
                    File.Exists(shortcut.TargetPath))
                    icon = FromShellItem(shortcut.TargetPath);
                if (icon == null && !string.IsNullOrEmpty(shortcut.TargetPath))
                    icon = FromFileIcon(shortcut.TargetPath);
                if (icon == null && !string.IsNullOrEmpty(shortcut.Aumid))
                    icon = FromAppsFolder(shortcut.Aumid);
                if (icon == null)
                    icon = FromFileIcon(trimmed);
            }
            else
            {
                shortcut = ShortcutResolver.Resolve(trimmed);
                icon = FromShellItem(trimmed);
                if (icon == null) icon = FromIconLocation(shortcut);
                if (icon == null) icon = FromFileIcon(trimmed);
            }
        }

        if (icon == null && windowFallback != IntPtr.Zero)
            icon = FromWindow(windowFallback);

        // Alguns aplicativos empacotados só expõem o ícone depois que a janela
        // está aberta; não guarde o fracasso para sempre.
        lock (_gate)
        {
            if (icon != null)
            {
                _cache[key] = icon;
                _negativeCache.Remove(key);
            }
            else
            {
                _negativeCache[key] = Environment.TickCount64 + 20_000;
            }
        }

        return icon;
    }

    /// <summary>Adiciona o selo circular com as iniciais do perfil.</summary>
    public ImageSource? GetProfileBadge(
        ImageSource? baseIcon, string? cacheKey, string badge, Color color)
    {
        if (baseIcon == null) return null;
        if (string.IsNullOrWhiteSpace(badge))
            return baseIcon;

        string key = (cacheKey ?? baseIcon.GetHashCode().ToString(CultureInfo.InvariantCulture)) +
                     "|" + badge + "|" + color;

        lock (_gate)
        {
            if (_badgeCache.TryGetValue(key, out ImageSource? cached)) return cached;
        }

        try
        {
            var visual = new DrawingVisual();
            using (DrawingContext context = visual.RenderOpen())
            {
                DrawUniform(context, baseIcon, BadgeSize, BadgeSize);

                const double radius = 61;
                var center = new Point(BadgeSize - radius - 7, BadgeSize - radius - 7);

                // Aro escuro discreto + borda branca fina, como o selo da barra
                // de tarefas do Windows, mas em uma escala mais limpa.
                context.DrawEllipse(new SolidColorBrush(Color.FromArgb(190, 14, 15, 18)),
                    null, center, radius + 6, radius + 6);
                context.DrawEllipse(new SolidColorBrush(color),
                    new Pen(new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)), 5),
                    center, radius, radius);

                var typeface = new Typeface(new FontFamily("Segoe UI"),
                    FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

                double fontSize = 92;
                FormattedText text = CreateText(badge, typeface, fontSize, center);
                while (text.Width > radius * 1.55 && fontSize > 40)
                {
                    fontSize -= 3;
                    text = CreateText(badge, typeface, fontSize, center);
                }

                context.DrawText(text, new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
            }

            var bitmap = new RenderTargetBitmap(BadgeSize, BadgeSize, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();

            lock (_gate)
            {
                _badgeCache[key] = bitmap;
            }
            return bitmap;
        }
        catch
        {
            return baseIcon;
        }
    }

    private static FormattedText CreateText(string text, Typeface typeface, double size, Point center) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            typeface, size, Brushes.White, 1.0)
        {
            // Left: a centralização é feita manualmente em GetProfileBadge
            // (DrawText em center - tamanho/2). Com Center, o FormattedText
            // já desenharia centrado na origem e o texto sairia deslocado.
            TextAlignment = TextAlignment.Left
        };

    private static void DrawUniform(DrawingContext context, ImageSource source, double width, double height)
    {
        double sourceWidth = source.Width > 0 ? source.Width : width;
        double sourceHeight = source.Height > 0 ? source.Height : height;
        double scale = Math.Min(width / sourceWidth, height / sourceHeight);
        double drawWidth = sourceWidth * scale;
        double drawHeight = sourceHeight * scale;

        context.DrawImage(source, new Rect(
            (width - drawWidth) / 2, (height - drawHeight) / 2, drawWidth, drawHeight));
    }

    // -----------------------------------------------------------------
    // Extração
    // -----------------------------------------------------------------

    private static ImageSource? FromAppsFolder(string aumid)
    {
        string parsingName = aumid.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
            ? aumid
            : "shell:AppsFolder\\" + aumid;

        return FromShellItem(parsingName);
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

    private static ImageSource? FromIconLocation(ShortcutInfo? shortcut)
    {
        if (shortcut == null || string.IsNullOrWhiteSpace(shortcut.IconLocation)) return null;

        string path = Environment.ExpandEnvironmentVariables(shortcut.IconLocation.Trim().Trim('"'));
        path = path.TrimEnd(',');

        try
        {
            if (!File.Exists(path)) return null;

            uint extracted = ExtractIconEx(path, shortcut.IconIndex, out IntPtr large, out IntPtr small, 1);
            if (extracted == 0) return null;

            IntPtr handle = large != IntPtr.Zero ? large : small;
            try
            {
                if (handle == IntPtr.Zero) return null;

                var bitmap = Imaging.CreateBitmapSourceFromHIcon(
                    handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bitmap.Freeze();
                return bitmap;
            }
            finally
            {
                if (large != IntPtr.Zero) DestroyIcon(large);
                if (small != IntPtr.Zero && small != large) DestroyIcon(small);
            }
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? FromFileIcon(string path)
    {
        try
        {
            path = path.Trim().Trim('"');
            if (path.Length == 0) return null;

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

            if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero)
            {
                uint extracted = ExtractIconEx(path, 0, out IntPtr large, out IntPtr small, 1);
                if (extracted == 0) return null;

                IntPtr handle = large != IntPtr.Zero ? large : small;
                try
                {
                    if (handle == IntPtr.Zero) return null;
                    var icon = Imaging.CreateBitmapSourceFromHIcon(
                        handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    icon.Freeze();
                    return icon;
                }
                finally
                {
                    if (large != IntPtr.Zero) DestroyIcon(large);
                    if (small != IntPtr.Zero && small != large) DestroyIcon(small);
                }
            }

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

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(
        string lpszFile, int nIconIndex, out IntPtr phiconLarge, out IntPtr phiconSmall, uint nIcons);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
