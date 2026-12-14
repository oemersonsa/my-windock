using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Dock.Services;

public sealed record ShortcutInfo(
    string? TargetPath,
    string? Arguments,
    string? Aumid,
    string? IconLocation = null,
    int IconIndex = 0);

/// <summary>Resolve atalhos .lnk (destino, argumentos, ícone e AppUserModelID).</summary>
public static class ShortcutResolver
{
    private static readonly Dictionary<string, ShortcutInfo> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

    public static ShortcutInfo Resolve(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return new ShortcutInfo(null, null, null);

        lock (Gate)
        {
            if (Cache.TryGetValue(path, out var cached)) return cached;
        }

        ShortcutInfo info = path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
            ? ResolveLink(path)
            : new ShortcutInfo(path, null, null);

        lock (Gate)
        {
            Cache[path] = info;
        }
        return info;
    }

    private static ShortcutInfo ResolveLink(string path)
    {
        object? shellLink = null;
        try
        {
            shellLink = new ShellLinkCoClass();
            ((IPersistFile)shellLink).Load(path, 0);

            var link = (IShellLinkW)shellLink;
            var target = new StringBuilder(1024);
            var findData = new Win32FindData();
            link.GetPath(target, target.Capacity, ref findData, 0);

            var arguments = new StringBuilder(1024);
            link.GetArguments(arguments, arguments.Capacity);

            var iconLocation = new StringBuilder(1024);
            link.GetIconLocation(iconLocation, iconLocation.Capacity, out int iconIndex);

            string targetPath = target.ToString();
            string args = arguments.ToString();
            string iconPath = iconLocation.ToString();

            return new ShortcutInfo(
                string.IsNullOrEmpty(targetPath) ? null : targetPath,
                string.IsNullOrEmpty(args) ? null : args,
                ReadAumid(path) ?? ExtractAumid(targetPath, args),
                string.IsNullOrEmpty(iconPath) ? null : iconPath,
                iconIndex);
        }
        catch
        {
            return new ShortcutInfo(null, null, null);
        }
        finally
        {
            if (shellLink != null) Marshal.ReleaseComObject(shellLink);
        }
    }

    private static string? ExtractAumid(string? target, string? args)
    {
        var match = Regex.Match(args ?? "", @"shell:AppsFolder\\([^\s""']+)", RegexOptions.IgnoreCase);
        if (match.Success) return match.Groups[1].Value.Trim();

        match = Regex.Match(target ?? "", @"shell:AppsFolder\\([^\s""']+)", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value.Trim() : null;
    }

    /// <summary>
    /// Lê System.AppUserModel.ID do próprio .lnk. Atalhos de aplicativos da
    /// Microsoft Store guardam a identidade do pacote nessa propriedade.
    /// </summary>
    private static string? ReadAumid(string path)
    {
        object? storeObject = null;
        try
        {
            Guid iid = typeof(IPropertyStore).GUID;
            int hr = SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref iid, out storeObject);
            if (hr != 0 || storeObject is not IPropertyStore store) return null;

            var key = new PropertyKey
            {
                FormatId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
                PropertyId = 5 // System.AppUserModel.ID
            };

            store.GetValue(ref key, out PropVariant value);
            try
            {
                if (value.VarType != 31 /* VT_LPWSTR */ || value.Pointer == IntPtr.Zero)
                    return null;

                string text = Marshal.PtrToStringUni(value.Pointer)?.Trim() ?? "";
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }
            finally
            {
                PropVariantClear(ref value);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            if (storeObject != null) Marshal.ReleaseComObject(storeObject);
        }
    }

    // -----------------------------------------------------------------
    // COM interop
    // -----------------------------------------------------------------

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass
    {
    }

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch,
            ref Win32FindData pfd, uint fFlags);

        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string? pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey
    {
        public Guid FormatId;
        public uint PropertyId;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort VarType;

        // A união do PROPVARIANT começa no deslocamento 8 tanto em x86 quanto
        // em x64. O tamanho explícito evita corrupção quando o COM escreve o
        // valor completo (por exemplo, DECIMAL).
        [FieldOffset(8)] public IntPtr Pointer;

        [FieldOffset(8)] public long LongValue;
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint propertyCount);
        void GetAt(uint propertyIndex, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
        void SetValue(ref PropertyKey key, ref PropVariant value);
        void Commit();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHGetPropertyStoreFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        uint flags,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out object? ppv);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Size = 592)]
    private struct Win32FindData
    {
        public uint dwFileAttributes;
    }
}
