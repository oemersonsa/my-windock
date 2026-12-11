using System.Diagnostics;
using System.IO;
using Dock.Models;

namespace Dock.Services;

/// <summary>Enumera janelas de nível superior e agrupa por aplicativo.</summary>
public sealed class WindowService
{
    private readonly int _ownPid = Environment.ProcessId;

    // Janelas do próprio Windows/Explorer que não devem aparecer no dock.
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow", "ApplicationManager_DesktopShellWindow",
        "XamlExplorerHostIslandWindow", "TopLevelWindowForOverflowXamlIsland",
        "NotifyIconOverflowWindow", "MultitaskingViewFrame", "ForegroundStaging",
        "TaskListThumbnailWnd", "TaskListOverlayWnd", "Windows.Internal.Shell.TabProxyWindow",
        "Shell_InputSwitchTopLevelWindow", "EdgeUiInputTopLevelWindow", "NarratorHelperWindow",
        "MSCTFIME UI", "IME", "GDI+ Hook Window Class", "SysShadow", "DWM Notification Window"
    };

    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "ApplicationFrameHost.exe", "TextInputHost.exe", "ShellExperienceHost.exe",
        "StartMenuExperienceHost.exe", "SearchHost.exe", "SearchApp.exe",
        "LockApp.exe", "Widgets.exe", "WidgetService.exe"
    };

    public List<RunningApp> GetRunningApps()
    {
        var windows = new List<AppWindow>();

        Native.EnumWindows((hwnd, _) =>
        {
            if (TryGetWindow(hwnd, out AppWindow? window) && window != null)
                windows.Add(window);
            return true;
        }, IntPtr.Zero);

        var apps = new List<RunningApp>();
        var byKey = new Dictionary<string, RunningApp>(StringComparer.OrdinalIgnoreCase);
        var processCache = new Dictionary<int, ProcessInfo>();

        foreach (AppWindow window in windows)
        {
            if (!processCache.TryGetValue(window.ProcessId, out ProcessInfo info))
            {
                info = ResolveProcess(window.Handle, window.ProcessId);
                processCache[window.ProcessId] = info;
            }

            bool perWindow = IsPerWindowApp(info.ExePath);

            string key = perWindow
                ? "hwnd:" + window.Handle.ToInt64()
                : !string.IsNullOrEmpty(info.ExePath)
                    ? "exe:" + info.ExePath.ToLowerInvariant()
                    : !string.IsNullOrEmpty(info.Aumid)
                        ? "aumid:" + info.Aumid.ToLowerInvariant()
                        : "pid:" + info.Pid;

            if (!byKey.TryGetValue(key, out RunningApp? app))
            {
                app = new RunningApp
                {
                    Key = key,
                    // Navegadores com perfis: cada janela é um item separado e o
                    // título ajuda a diferenciar os perfis no dock.
                    Name = perWindow && !string.IsNullOrWhiteSpace(window.Title)
                        ? TrimTitle(window.Title)
                        : info.Name,
                    ExePath = info.ExePath,
                    Aumid = info.Aumid
                };
                byKey[key] = app;
                apps.Add(app);
            }

            app.Windows.Add(window);
        }

        return apps;
    }

    private static string TrimTitle(string title)
    {
        title = title.Trim();
        return title.Length <= 64 ? title : title[..61] + "…";
    }

    /// <summary>
    /// Navegadores que hospedam perfis diferentes no mesmo executável não devem
    /// ser agrupados: cada janela passa a ter seu próprio ícone.
    /// </summary>
    public static bool IsPerWindowApp(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return false;

        string file = Path.GetFileName(exePath);
        return file.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase) ||
               file.Equals("msedge.exe", StringComparison.OrdinalIgnoreCase) ||
               file.Equals("brave.exe", StringComparison.OrdinalIgnoreCase) ||
               file.Equals("vivaldi.exe", StringComparison.OrdinalIgnoreCase) ||
               file.Equals("opera.exe", StringComparison.OrdinalIgnoreCase);
    }

    private bool TryGetWindow(IntPtr hwnd, out AppWindow? window)
    {
        window = null;

        if (!Native.IsWindowVisible(hwnd)) return false;

        string title = Native.GetWindowTitle(hwnd).Trim();
        if (title.Length == 0) return false;

        string cls = Native.GetClassName(hwnd);
        if (IgnoredClasses.Contains(cls)) return false;

        long exStyle = Native.GetExStyle(hwnd);
        if ((exStyle & Native.WS_EX_TOOLWINDOW) != 0) return false;
        if (Native.HasOwner(hwnd)) return false;

        if (Native.IsCloaked(hwnd)) return false;

        Native.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == (uint)_ownPid) return false;

        if (!Native.GetWindowRect(hwnd, out Native.RECT rect) || rect.Width < 2 || rect.Height < 2)
            return false;

        window = new AppWindow(hwnd, (int)pid, title, Native.IsIconic(hwnd));
        return true;
    }

    private static ProcessInfo ResolveProcess(IntPtr hwnd, int pid)
    {
        string? exe = Native.GetProcessPath(pid);

        // Aplicativos UWP são hospedados pelo ApplicationFrameHost.
        if (exe != null &&
            Path.GetFileName(exe).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            int hosted = FindHostedProcess(hwnd, pid);
            if (hosted != 0)
            {
                string? hostedExe = Native.GetProcessPath(hosted);
                if (hostedExe != null)
                {
                    pid = hosted;
                    exe = hostedExe;
                }
            }
        }

        string? aumid = Native.GetAumid(pid);
        return new ProcessInfo(pid, exe, aumid, GetDisplayName(exe, aumid));
    }

    private static int FindHostedProcess(IntPtr hwnd, int hostPid)
    {
        int found = 0;

        Native.EnumChildWindows(hwnd, (child, _) =>
        {
            Native.GetWindowThreadProcessId(child, out uint pid);
            if (pid == 0 || pid == (uint)hostPid) return true;

            string? path = Native.GetProcessPath((int)pid);
            if (string.IsNullOrEmpty(path)) return true;

            string fileName = Path.GetFileName(path);
            if (IgnoredProcesses.Contains(fileName)) return true;
            if (fileName.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) return true;

            found = (int)pid;
            return false;
        }, IntPtr.Zero);

        return found;
    }

    private static string GetDisplayName(string? exePath, string? aumid)
    {
        if (!string.IsNullOrEmpty(exePath))
        {
            try
            {
                string? description = FileVersionInfo.GetVersionInfo(exePath).FileDescription;
                if (!string.IsNullOrWhiteSpace(description))
                    return description.Trim();
            }
            catch
            {
                // segue para o nome do arquivo
            }

            string fileName = Path.GetFileNameWithoutExtension(exePath);
            if (!string.IsNullOrWhiteSpace(fileName))
                return fileName;
        }

        if (!string.IsNullOrEmpty(aumid))
        {
            string package = aumid.Split('!')[0];
            package = package.Split('_')[0];
            int dot = package.LastIndexOf('.');
            if (dot >= 0 && dot < package.Length - 1)
                return package[(dot + 1)..];
        }

        return "Aplicativo";
    }

    private readonly record struct ProcessInfo(int Pid, string? ExePath, string? Aumid, string Name);
}
