using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Dock.Services;

/// <summary>Idioma / layout de teclado em uso no aplicativo em primeiro plano.</summary>
public static class KeyboardService
{
    private const uint KLF_NOTELLSHELL = 0x00000080;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadKeyboardLayout(string klid, uint flags);

    private static readonly object CacheLock = new();
    private static List<KeyboardInfo> _cached = new();
    private static DateTime _cachedAt = DateTime.MinValue;

    public readonly record struct KeyboardInfo(string Code, string DisplayName, IntPtr Hkl);

    public static KeyboardInfo GetCurrent()
    {
        IntPtr hkl = Native.GetForegroundKeyboardLayout();

        foreach (KeyboardInfo layout in GetLayouts())
        {
            if (layout.Hkl == hkl) return layout;
        }

        return Describe(hkl);
    }

    public static KeyboardInfo Describe(IntPtr hkl)
    {
        int langId = (int)(hkl.ToInt64() & 0xFFFF);

        string code = "??";
        string name = "Teclado";

        try
        {
            var culture = CultureInfo.GetCultureInfo(langId);
            code = culture.TwoLetterISOLanguageName.ToUpperInvariant();
            name = culture.DisplayName;

            if (!string.IsNullOrEmpty(name))
                name = char.ToUpper(name[0], culture) + name[1..];
        }
        catch
        {
            // mantém os padrões
        }

        return new KeyboardInfo(code, name, hkl);
    }

    /// <summary>Layouts instalados pelo usuário, com o nome de cada variante (ABNT, ABNT2...).</summary>
    public static List<KeyboardInfo> GetLayouts()
    {
        lock (CacheLock)
        {
            if (_cached.Count > 0 && DateTime.UtcNow - _cachedAt < TimeSpan.FromSeconds(15))
                return _cached;

            var result = new List<KeyboardInfo>();

            foreach (string klid in ReadPreloadLayouts())
            {
                int langId = int.TryParse(klid[^4..], NumberStyles.HexNumber, null, out int parsed)
                    ? parsed
                    : 0;

                IntPtr hkl = TryLoadLayout(klid, langId);
                if (hkl == IntPtr.Zero) continue;
                if (result.Any(r => r.Hkl == hkl)) continue;

                if (langId == 0)
                    langId = (int)(hkl.ToInt64() & 0xFFFF);

                KeyboardInfo info = Describe(new IntPtr((long)(uint)langId));
                string? layoutLabel = ReadLayoutText(klid);

                if (!string.IsNullOrWhiteSpace(layoutLabel))
                    info = info with { DisplayName = $"{info.DisplayName} · {Shorten(layoutLabel!)}" };

                result.Add(info with { Hkl = hkl });
            }

            // Fallback: lista fornecida pelo Windows (sem nomes de variante).
            if (result.Count == 0)
            {
                foreach (IntPtr hkl in Native.GetKeyboardLayouts())
                {
                    if (result.Any(r => r.Hkl == hkl)) continue;
                    result.Add(Describe(hkl));
                }
            }

            _cached = result;
            _cachedAt = DateTime.UtcNow;
            return result;
        }
    }

    private static IntPtr TryLoadLayout(string klid, int langId)
    {
        IntPtr hkl = SafeLoad(klid);
        if (MatchesLanguage(hkl, langId)) return hkl;

        // Entradas substituídas ("d0010416") não carregam diretamente; o KLID
        // efetivo é a variante "00010416".
        if (klid.Length == 8 && klid.StartsWith("d0", StringComparison.OrdinalIgnoreCase))
        {
            hkl = SafeLoad("00" + klid[2..]);
            if (MatchesLanguage(hkl, langId)) return hkl;
        }

        return IntPtr.Zero;
    }

    private static IntPtr SafeLoad(string klid)
    {
        try
        {
            return LoadKeyboardLayout(klid, KLF_NOTELLSHELL);
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    private static bool MatchesLanguage(IntPtr hkl, int langId) =>
        hkl != IntPtr.Zero && (int)(hkl.ToInt64() & 0xFFFF) == langId;

    private static IEnumerable<string> ReadPreloadLayouts()
    {
        var list = new List<(int Order, string Klid)>();

        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Keyboard Layout\Preload");
            if (key != null)
            {
                foreach (string name in key.GetValueNames())
                {
                    if (key.GetValue(name) is not string klid || klid.Length != 8) continue;
                    int order = int.TryParse(name, out int parsed) ? parsed : int.MaxValue;
                    list.Add((order, klid));
                }
            }
        }
        catch
        {
            // melhor esforço
        }

        return list.OrderBy(entry => entry.Order).Select(entry => entry.Klid);
    }

    private static string? ReadLayoutText(string klid)
    {
        string? text = ReadLayoutTextExact(klid);
        if (text != null) return text;

        // Layouts substituídos usam prefixo "d0" (ex.: d0010416 -> 00010416).
        if (klid.Length == 8 && klid.StartsWith("d0", StringComparison.OrdinalIgnoreCase))
            return ReadLayoutTextExact("00" + klid[2..]);

        return null;
    }

    private static string? ReadLayoutTextExact(string klid)
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Keyboard Layouts\" + klid);

            return key?.GetValue("Layout Text") as string;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>"Portuguese (Brazilian ABNT2)" -> "ABNT2"; "US" -> "US".</summary>
    private static string Shorten(string layoutText)
    {
        string text = layoutText.Trim();

        int open = text.LastIndexOf('(');
        int close = text.LastIndexOf(')');
        if (open >= 0 && close > open)
            text = text[(open + 1)..close].Trim();

        string[] parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1 && parts[0].EndsWith("ian", StringComparison.OrdinalIgnoreCase))
            text = string.Join(' ', parts.Skip(1));

        return text;
    }
}
