using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Dock.Services;

public sealed record ShortcutInfo(string? TargetPath, string? Arguments, string? Aumid);

/// <summary>Resolve atalhos .lnk (destino, argumentos e AppUserModelID).</summary>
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

            string targetPath = target.ToString();
            string args = arguments.ToString();

            return new ShortcutInfo(
                string.IsNullOrEmpty(targetPath) ? null : targetPath,
                string.IsNullOrEmpty(args) ? null : args,
                ExtractAumid(targetPath, args));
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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Size = 592)]
    private struct Win32FindData
    {
        public uint dwFileAttributes;
    }
}
