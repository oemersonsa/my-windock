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
    public List<AppWindow> Windows { get; set; } = new();
    public ImageSource? Icon { get; set; }

    public bool IsRunning => Windows.Count > 0;
    public bool IsActive { get; set; }
    public bool IsHidden => IsPinned && Pin?.Hidden == true;
}

/// <summary>Aplicativo fixado, persistido na configuração.</summary>
public sealed class PinnedApp
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string? Arguments { get; set; }

    /// <summary>Quando verdadeiro, o ícone fica na gaveta em vez de aparecer no dock.</summary>
    public bool Hidden { get; set; }
}
