using System.IO;
using Dock.Models;

namespace Dock.Services;

/// <summary>Importa os atalhos fixados na barra de tarefas do Windows.</summary>
public static class PinImporter
{
    public static List<PinnedApp> ImportTaskbarPins()
    {
        var result = new List<PinnedApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

            if (Directory.Exists(dir))
            {
                foreach (string file in Directory.GetFiles(dir, "*.lnk")
                             .OrderBy(f => Path.GetFileName(f), StringComparer.CurrentCultureIgnoreCase))
                {
                    if (!seen.Add(file)) continue;

                    ShortcutInfo info = ShortcutResolver.Resolve(file);
                    BrowserProfile? profile = !string.IsNullOrWhiteSpace(info.TargetPath)
                        ? BrowserProfileService.Resolve(info.TargetPath, info.Arguments)
                        : null;

                    string name = Path.GetFileNameWithoutExtension(file);
                    if (profile != null)
                        name = $"{profile.Browser} – {profile.DisplayName}";

                    result.Add(new PinnedApp
                    {
                        Name = name,
                        Path = file,
                        Aumid = info.Aumid,
                        ProfileDirectory = profile?.Directory ??
                                           BrowserProfileService.ProfileDirectoryFromArguments(info.Arguments),
                        UserDataDirectory = profile?.UserDataDirectory ??
                                            BrowserProfileService.UserDataDirectoryFromArguments(info.Arguments),
                        ProfileName = profile?.DisplayName
                    });
                }
            }
        }
        catch (Exception ex)
        {
            AppConfig.Log("Falha ao importar fixados da barra de tarefas: " + ex.Message);
        }

        return result;
    }

    public static List<PinnedApp> DefaultPins()
    {
        var pins = new List<PinnedApp>();

        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string explorer = Path.Combine(windows, "explorer.exe");
        if (File.Exists(explorer))
            pins.Add(new PinnedApp { Name = "Explorador de Arquivos", Path = explorer });

        string? browser = FirstExisting(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                @"Microsoft\Edge\Application\msedge.exe"));

        if (browser != null)
            pins.Add(new PinnedApp
            {
                Name = BrowserProfileService.BrowserDisplayName(browser),
                Path = browser
            });

        string notepad = Path.Combine(windows, "System32", "notepad.exe");
        if (File.Exists(notepad))
            pins.Add(new PinnedApp { Name = "Bloco de Notas", Path = notepad });

        string terminal = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Microsoft\WindowsApps\wt.exe");
        if (File.Exists(terminal))
            pins.Add(new PinnedApp { Name = "Terminal", Path = terminal });

        return pins;
    }

    private static string? FirstExisting(params string[] paths) =>
        paths.FirstOrDefault(File.Exists);
}
