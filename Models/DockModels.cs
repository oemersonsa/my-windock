using System.Text.Json.Serialization;
using System.Windows.Media;

namespace Dock.Models;

/// <summary>Uma janela de nível superior pertencente a um aplicativo.</summary>
public sealed record AppWindow(IntPtr Handle, int ProcessId, string Title, bool IsMinimized);

/// <summary>Um aplicativo em execução (janelas agrupadas).</summary>
public sealed class RunningApp
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string? ExePath { get; init; }
    public string? Aumid { get; init; }

    /// <summary>Perfil de navegador, quando o aplicativo hospeda mais de um.</summary>
    public string? ProfileDirectory { get; init; }
    public string? UserDataDirectory { get; init; }
    public string? ProfileName { get; init; }

    public List<AppWindow> Windows { get; } = new();
}

/// <summary>Um item exibido no dock (fixado, em execução ou ambos).</summary>
public sealed class DockItem
{
    public string Key { get; init; } = "";
    public string Name { get; set; } = "";
    public string? LaunchPath { get; init; }
    public string? LaunchArguments { get; init; }
    public string? IconPath { get; init; }
    public string? Aumid { get; init; }
    public IntPtr IconWindow { get; init; }
    public bool IsPinned { get; init; }
    public PinnedApp? Pin { get; init; }
    public string? ProfileDirectory { get; init; }
    public string? UserDataDirectory { get; init; }
    public string? ProfileName { get; init; }
    public string? ProfileBadge { get; init; }
    public Color? ProfileColor { get; init; }
    public List<AppWindow> Windows { get; set; } = new();
    public ImageSource? Icon { get; set; }

    public bool IsRunning => Windows.Count > 0;
    public bool IsActive { get; set; }
}

/// <summary>Aplicativo fixado, persistido na configuração.</summary>
public sealed class PinnedApp
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string? Arguments { get; set; }

    /// <summary>Identidade de aplicativos empacotados (Microsoft Store/MSIX).</summary>
    public string? Aumid { get; set; }

    /// <summary>Diretório do perfil de navegador (ex.: "Default", "Profile 1").</summary>
    public string? ProfileDirectory { get; set; }

    /// <summary>Diretório de dados do usuário do navegador, quando diferente do padrão.</summary>
    public string? UserDataDirectory { get; set; }

    /// <summary>Nome legível do perfil, preservado para sobreviver a reinícios.</summary>
    public string? ProfileName { get; set; }

    /// <summary>
    /// Identidade do item fixado. Dois perfis do mesmo navegador compartilham o
    /// mesmo executável, mas têm argumentos/perfil diferentes.
    /// </summary>
    [JsonIgnore]
    public string Identity
    {
        get
        {
            string path = Path.Trim().ToLowerInvariant();
            string details = string.Join("|",
                    ProfileDirectory ?? "",
                    UserDataDirectory ?? "",
                    Arguments ?? "")
                .Trim().ToLowerInvariant();
            return path + "|" + details;
        }
    }

    /// <summary>Campo mantido apenas para ler configurações antigas; a gaveta foi removida.</summary>
    public bool Hidden { get; set; }
}
