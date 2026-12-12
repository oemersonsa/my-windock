using System.IO;
using System.Text.Json;
using Dock.Models;

namespace Dock.Services;

/// <summary>Configuração persistida em %APPDATA%\Dock\config.json.</summary>
public sealed class AppConfig
{
    public double BackgroundOpacity { get; set; } = 0.58;
    public double Height { get; set; } = 56;
    public double IconSize { get; set; } = 42;
    public bool HideWindowsTaskbar { get; set; } = true;
    public bool AutoHideFullscreen { get; set; } = true;

    /// <summary>Reserva espaço para que janelas maximizadas terminem acima do dock.</summary>
    public bool DodgeWindows { get; set; } = true;

    public bool RunAtStartup { get; set; }
    public string TintColor { get; set; } = "#1C1C1F";
    public List<PinnedApp> Pinned { get; set; } = new();
    public bool Seeded { get; set; }

    /// <summary>Efeito de magnificação ao passar o mouse sobre os ícones.</summary>
    public MagnificationOptions Magnification { get; set; } = new();

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dock");

    public static string ConfigPath => Path.Combine(Folder, "config.json");
    public static string LogPath => Path.Combine(Folder, "dock.log");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigPath), JsonOptions);
                if (cfg != null)
                {
                    cfg.Pinned ??= new List<PinnedApp>();
                    cfg.Normalize();
                    if (!cfg.Seeded)
                    {
                        SeedIfEmpty(cfg);
                        cfg.Seeded = true;
                        cfg.Save();
                    }
                    return cfg;
                }
            }
        }
        catch (Exception ex)
        {
            Log("Falha ao carregar a configuração: " + ex);
        }

        var created = new AppConfig();
        SeedIfEmpty(created);
        created.Seeded = true;
        created.Save();
        return created;
    }

    private static void SeedIfEmpty(AppConfig cfg)
    {
        if (cfg.Pinned.Count > 0) return;
        cfg.Pinned = PinImporter.ImportTaskbarPins();
        if (cfg.Pinned.Count == 0)
            cfg.Pinned = PinImporter.DefaultPins();
    }

    public void Normalize()
    {
        BackgroundOpacity = Math.Clamp(BackgroundOpacity, 0.05, 1);
        Height = Math.Clamp(Height, 44, 80);
        IconSize = Math.Clamp(IconSize, 20, 56);
        if (string.IsNullOrWhiteSpace(TintColor)) TintColor = "#1C1C1F";
        Magnification ??= new MagnificationOptions();
        Magnification.Normalize();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception ex)
        {
            Log("Falha ao salvar a configuração: " + ex);
        }
    }

    public static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch
        {
            // ignorado
        }
    }
}
