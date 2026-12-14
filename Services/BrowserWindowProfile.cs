using System.Collections.Concurrent;
using System.Windows.Automation;

namespace Dock.Services;

/// <summary>
/// Descobre o perfil de uma janela de navegador Chromium pela própria
/// interface. O Chrome pode hospedar janelas de perfis diferentes no mesmo
/// processo (a linha de comando só traz o perfil da primeira janela), então a
/// interface é a única fonte confiável por janela.
/// </summary>
public static class BrowserWindowProfile
{
    private sealed record Entry(BrowserProfile? Profile, int ProcessId, long At, long LifetimeMs);

    private static readonly ConcurrentDictionary<IntPtr, Entry> Cache = new();

    // Perfil confirmado pela interface da janela pode ficar em cache por
    // minutos. O fallback pela linha de comando, não: se a janela ainda
    // estava carregando na primeira leitura, ela precisa ser relida em
    // seguida para não ficar com o perfil errado do processo.
    private const long UiLifetime = 5 * 60 * 1000;
    private const long FallbackLifetime = 15 * 1000;

    public static BrowserProfile? TryGet(IntPtr hwnd, int pid, string? exePath, string? commandLine)
    {
        if (hwnd == IntPtr.Zero || !BrowserProfileService.IsSupportedBrowser(exePath))
            return null;

        long now = Environment.TickCount64;
        if (Cache.TryGetValue(hwnd, out Entry? cached) &&
            cached.ProcessId == pid && now - cached.At < cached.LifetimeMs)
            return cached.Profile;

        (BrowserProfile? profile, bool fromUi) = ReadFromWindow(hwnd, exePath, commandLine);
        Cache[hwnd] = new Entry(profile, pid, now, fromUi ? UiLifetime : FallbackLifetime);

        if (Cache.Count > 256)
            Prune(now);

        return profile;
    }

    private static void Prune(long now)
    {
        foreach (var pair in Cache)
        {
            if (now - pair.Value.At > pair.Value.LifetimeMs)
                Cache.TryRemove(pair.Key, out _);
        }
    }

    private static (BrowserProfile? Profile, bool FromUi) ReadFromWindow(
        IntPtr hwnd, string? exePath, string? commandLine)
    {
        try
        {
            AutomationElement window = AutomationElement.FromHandle(hwnd);

            string? name = ReadAvatarName(window);
            if (string.IsNullOrWhiteSpace(name))
                name = ReadRootProfileName(window);

            string? userData =
                BrowserProfileService.UserDataDirectoryFromArguments(commandLine);

            if (!string.IsNullOrWhiteSpace(name))
            {
                BrowserProfile? byName =
                    BrowserProfileService.FindByName(exePath, userData, name);
                if (byName != null) return (byName, true);
            }
        }
        catch
        {
            // janela fechada, sem suporte a UI Automation ou bloqueada
        }

        // Sem informação pela interface: usa a linha de comando do processo.
        return (BrowserProfileService.Resolve(exePath, commandLine), false);
    }

    private static string? ReadAvatarName(AutomationElement window)
    {
        try
        {
            var buttons = new PropertyCondition(
                AutomationElement.ControlTypeProperty, ControlType.Button);
            AutomationElementCollection found = window.FindAll(
                TreeScope.Descendants, buttons);

            foreach (AutomationElement element in found)
            {
                try
                {
                    AutomationElement.AutomationElementInformation info = element.Current;
                    string className = info.ClassName ?? "";
                    string automationId = info.AutomationId ?? "";

                    bool avatar = className.Contains("avatar", StringComparison.OrdinalIgnoreCase) ||
                                  automationId.Contains("profile", StringComparison.OrdinalIgnoreCase);

                    if (avatar && !string.IsNullOrWhiteSpace(info.Name))
                        return info.Name.Trim();
                }
                catch
                {
                    // elemento removido durante a enumeração
                }
            }
        }
        catch
        {
            // árvore indisponível
        }

        return null;
    }

    private static string? ReadRootProfileName(AutomationElement window)
    {
        try
        {
            var condition = new PropertyCondition(
                AutomationElement.ClassNameProperty, "BrowserRootView");
            AutomationElement? root = window.FindFirst(TreeScope.Descendants, condition);
            string name = root?.Current.Name ?? "";

            // "Título da guia - Google Chrome: Nome do perfil"
            int index = name.LastIndexOf(": ", StringComparison.Ordinal);
            if (index > 0 && index + 2 < name.Length)
            {
                string profile = name[(index + 2)..].Trim();
                if (profile.Length > 0 && profile.Length < 120) return profile;
            }
        }
        catch
        {
            // sem BrowserRootView
        }

        return null;
    }
}
