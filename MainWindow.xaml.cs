using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dock.Controls;
using Dock.Models;
using Dock.Services;

namespace Dock;

public partial class MainWindow : Window
{
    private readonly AppConfig _config;
    private readonly WindowService _windowService = new();
    private readonly IconService _iconService = new();
    private readonly AudioService _audio = new();
    private readonly WlanService _wlan = new();
    private readonly SystemTrayViewModel _systemTrayVm = new();

    private readonly List<IconSlot> _slots = new();
    private readonly Dictionary<string, IconSlot> _slotsByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DockItem> _items = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _runningOrder = new();

    private DispatcherTimer? _tickTimer;
    private DispatcherTimer? _refreshSoonTimer;
    private DispatcherTimer? _popupWatchTimer;
    private bool _leftWasDown;
    private SettingsWindow? _settings;

    private static bool _watchdogStarted;
    private static readonly object WatchdogLock = new();

    private IntPtr _hwnd;
    private bool _closing;
    private bool _taskbarHiddenByUs;
    private bool _refreshing;
    private string _signature = "";
    private double _effectiveIconSize = 42;

    // Magnificação: estado do ponteiro e molas por ícone.
    private bool _pointerInsideDock;
    private double _pointerX = -10000;
    private double _pointerTargetX = -10000;
    private long _lastMagnifyFrameTicks;
    private bool _magnifyRendering;
    private double[] _magnifyScales = Array.Empty<double>();
    private double[] _magnifyVelocities = Array.Empty<double>();
    private double[] _magnifyCenters = Array.Empty<double>();
    private double[] _magnifyHalves = Array.Empty<double>();
    private double _magnifyRowWidth;
    private double _magnifyEdge;
    private IconSlot? _magnifyRaisedSlot;

    // Arrastar para reposicionar: slot segurado, posição inicial (coordenadas
    // do AppsRow) e deslocamento já aplicado ao ícone durante o arrasto.
    private IconSlot? _dragSlot;
    private Point _dragStartPoint;
    private bool _dragActive;
    private double _dragDeltaX;

    // Tela cheia: dock oculto enquanto um app/vídeo está em fullscreen,
    // revelado ao encostar o mouse na borda inferior (estilo macOS).
    private DispatcherTimer? _fullscreenTimer;
    private bool _fullscreenHidden;
    private bool _shownByEdge;

    private int _systemTickCounter;
    private ContextMenu? _openMenu;
    private WlanService.WifiState _wifi;
    private bool _wifiChecked;
    private bool _muted;
    private int _volumePercent = 50;

    private static string WindowsFolder => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static string ExplorerExe => Path.Combine(WindowsFolder, "explorer.exe");

    public int PinnedCount => _config.Pinned.Count;

    public MainWindow(AppConfig config)
    {
        InitializeComponent();
        _config = config;
        _config.Normalize();
        _config.RunAtStartup = StartupManager.IsEnabled();

        StartSlot.MouseEnter += (_, _) => AnimateStart(1.09);
        StartSlot.MouseLeave += (_, _) => AnimateStart(1.0);
        VolumeSlider.ValueChanged += VolumeSlider_ValueChanged;

        // Área de sistema: o controle apenas exibe o ViewModel e repassa os
        // cliques aos handlers existentes desta janela.
        SystemTrayControl.ViewModel = _systemTrayVm;
        SystemTrayControl.WifiClicked += Wifi_Click;
        SystemTrayControl.PillClicked += Wifi_Click;
        SystemTrayControl.VolumeClicked += Volume_Click;
        SystemTrayControl.BatteryClicked += Battery_Click;
        SystemTrayControl.ClockClicked += Clock_Click;
        VolumePopup.PlacementTarget = SystemTrayControl.VolumeHitElement;

        ApplyChrome();
        RefreshApps(force: true);
        UpdateClockAndBattery();
        UpdateSystemIcons(refreshWifi: true);
        StartTimers();
    }

    // ------------------------------------------------------------------
    // Inicialização / configuração
    // ------------------------------------------------------------------

    private void StartTimers()
    {
        _tickTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _tickTimer.Tick += (_, _) => OnTick();
        _tickTimer.Start();

        _refreshSoonTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _refreshSoonTimer.Tick += (_, _) =>
        {
            _refreshSoonTimer.Stop();
            RefreshApps(force: false);
        };

        // Fecha menus/popups abertos quando o usuário clica fora do dock.
        _popupWatchTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(55)
        };
        _popupWatchTimer.Tick += (_, _) => WatchPopupClicks();

        // Polling rápido (250ms) de tela cheia + revelação pela borda inferior;
        // só chamadas Win32 baratas, sem custo quando nada muda.
        _fullscreenTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _fullscreenTimer.Tick += (_, _) => UpdateFullscreenVisibility();
        _fullscreenTimer.Start();
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        Native.MakeDockWindow(_hwnd);
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateTaskbarVisibility();
        UpdateWorkArea();
        Reposition();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => Reposition();

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Reposition();
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        StopMagnificationLoop();
        _tickTimer?.Stop();
        _refreshSoonTimer?.Stop();
        _popupWatchTimer?.Stop();
        _fullscreenTimer?.Stop();
        _config.Save();

        if (_settings != null)
        {
            _settings.Close();
            _settings = null;
        }

        VolumePopup.IsOpen = false;

        Native.RestoreWorkArea();

        if (_taskbarHiddenByUs)
            Native.ShowTaskbar();

        _audio.Dispose();
        _wlan.Dispose();
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        Application.Current.Shutdown(0);
    }

    private void Reposition()
    {
        if (_closing) return;
        double screenWidth = SystemParameters.PrimaryScreenWidth;
        double screenHeight = SystemParameters.PrimaryScreenHeight;
        double width = ActualWidth > 0 ? ActualWidth : Width;
        if (double.IsNaN(width) || width <= 0) return;

        double left = Math.Round((screenWidth - width) / 2.0);
        double top = Math.Round(screenHeight - Height);

        if (Math.Abs(Left - left) > 0.4 || Math.Abs(Top - top) > 0.4)
        {
            Left = left;
            Top = top;
        }
    }

    private void ApplyChrome()
    {
        _config.Normalize();

        double height = _config.Height;
        _effectiveIconSize = Math.Clamp(_config.IconSize, 20, Math.Max(20, height - 6));

        // Espaço transparente acima do dock para o ícone ampliado não ser cortado.
        double grow = Math.Ceiling(_effectiveIconSize * (_config.Magnification.MaxScale - 1.0));
        double headroom = Math.Max(18, grow + 10);
        Height = height + headroom;
        DockChrome.Height = height + headroom;
        DockBar.Height = height;
        DockBar.CornerRadius = new CornerRadius(Math.Min(18, height / 3.2));
        // Mesma altura dos slots dos aplicativos e desenho centrado: o centro
        // do Iniciar coincide com o centro dos demais ícones.
        StartSlot.Height = _effectiveIconSize + 8;

        // A fileira fica alinhada pela base; a margem inferior é calculada
        // para que o centro da fileira coincida com o centro da barra em
        // qualquer altura/tamanho configurado:
        // centro da barra = base - 4 - altura/2; centro da fileira =
        // base - margem - (ícone+8)/2  =>  margem = (altura - ícone)/2.
        double rowBottomMargin = Math.Max(0, (height - _effectiveIconSize) / 2.0);
        DockRowHost.Margin = new Thickness(7, 0, 7, rowBottomMargin);

        Color tint = ParseColor(_config.TintColor, Color.FromRgb(28, 28, 31));
        byte alpha = (byte)Math.Round(Math.Clamp(_config.BackgroundOpacity, 0, 1) * 255);
        DockBar.Background = new SolidColorBrush(Color.FromArgb(alpha, tint.R, tint.G, tint.B));
    }

    public void ApplyConfig()
    {
        if (_closing) return;

        ApplyChrome();
        UpdateTaskbarVisibility();
        UpdateWorkArea();
        _signature = "";
        RefreshApps(force: true);
        Reposition();
    }

    private static Color ParseColor(string? value, Color fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(value) &&
                ColorConverter.ConvertFromString(value) is Color color)
                return color;
        }
        catch
        {
            // usa o padrão
        }
        return fallback;
    }

    private void UpdateTaskbarVisibility()
    {
        if (_config.HideWindowsTaskbar)
        {
            Native.HideTaskbar();
            _taskbarHiddenByUs = true;
            StartWatchdog();
        }
        else if (_taskbarHiddenByUs)
        {
            Native.ShowTaskbar();
            _taskbarHiddenByUs = false;
        }
    }

    /// <summary>
    /// Faz as janelas maximizadas terminarem acima do dock, como se ele fosse
    /// a própria barra de tarefas. Basta desativar a opção para usar a tela toda.
    /// </summary>
    private void UpdateWorkArea()
    {
        if (!_closing && _config.DodgeWindows && _config.HideWindowsTaskbar)
            Native.ReserveDockSpace((int)Math.Ceiling(_config.Height + 10));
        else
            Native.RestoreWorkArea();
    }

    private void EnsureTaskbarHidden()
    {
        if (!_config.HideWindowsTaskbar || _closing) return;

        if (Native.IsTaskbarVisible())
        {
            Native.HideTaskbar();
            _taskbarHiddenByUs = true;
        }
    }

    /// <summary>
    /// Se o dock morrer de forma inesperada, este processo secundário
    /// devolve a barra de tarefas do Windows.
    /// </summary>
    private void StartWatchdog()
    {
        lock (WatchdogLock)
        {
            if (_watchdogStarted) return;
            _watchdogStarted = true;
        }

        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;

            string arguments = $"--watchdog {Environment.ProcessId}";

            // Quando iniciado por "dotnet run", o processo é o dotnet.exe.
            if (Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                string assembly = Path.Combine(AppContext.BaseDirectory, "Dock.dll");
                if (!File.Exists(assembly)) return;
                arguments = $"\"{assembly}\" {arguments}";
            }

            var info = new ProcessStartInfo(exe)
            {
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            Process? watchdog = Process.Start(info);
            AppConfig.Log($"Watchdog iniciado (dock {Environment.ProcessId}, watchdog {watchdog?.Id})");
        }
        catch (Exception ex)
        {
            AppConfig.Log("Falha ao iniciar o watchdog: " + ex.Message);
        }
    }

    // ------------------------------------------------------------------
    // Relógio, bateria e tela cheia
    // ------------------------------------------------------------------

    private void OnTick()
    {
        if (_closing) return;

        _systemTickCounter++;

        UpdateClockAndBattery();
        RefreshApps(force: false);
        UpdateFullscreenVisibility();
        EnsureTaskbarHidden();
        UpdateWorkArea();
        UpdateSystemIcons(refreshWifi: _systemTickCounter % 4 == 0);

        Reposition();
    }

    private bool _updatingVolume;

    private void UpdateSystemIcons(bool refreshWifi)
    {
        // Volume: o ViewModel escolhe o glifo; o popup de volume continua
        // sendo o desta janela (slider + silenciar).
        bool volumeAvailable = _audio.IsAvailable;
        if (volumeAvailable)
        {
            (int percent, bool muted) = _audio.GetState();
            _volumePercent = percent;
            _muted = muted;

            if (!VolumePopup.IsOpen)
            {
                _updatingVolume = true;
                VolumeSlider.Value = percent;
                _updatingVolume = false;
                VolumeFlyoutValue.Text = muted ? "Mudo" : percent + "%";
                MuteButton.Content = muted ? "Ativar som" : "Silenciar";
            }
        }

        _systemTrayVm.SetVolume(_volumePercent, _muted, volumeAvailable);

        // Wi-Fi / Ethernet
        if (refreshWifi || !_wifiChecked)
        {
            _wifi = _wlan.GetState();
            _wifiChecked = true;
        }

        _systemTrayVm.SetWifi(_wifi);
    }

    private void UpdateClockAndBattery()
    {
        _systemTrayVm.SetClock(DateTime.Now);
        _systemTrayVm.SetBattery(Native.GetBattery());
    }

    private void UpdateFullscreenVisibility()
    {
        if (_closing) return;

        if (!_config.AutoHideFullscreen)
        {
            ShowDockFromFullscreen();
            return;
        }

        bool fullscreen = Native.IsForegroundFullscreen(_hwnd, Environment.ProcessId);

        if (!fullscreen)
        {
            ShowDockFromFullscreen();
            return;
        }

        if (!_fullscreenHidden)
        {
            // Entrou em tela cheia (app, jogo ou vídeo/F11): esconde e aguarda
            // o mouse na borda inferior para revelar, como no macOS.
            _fullscreenHidden = true;
            _shownByEdge = false;
            Visibility = Visibility.Hidden;
            return;
        }

        UpdateEdgeReveal();
    }

    private void ShowDockFromFullscreen()
    {
        _fullscreenHidden = false;
        _shownByEdge = false;

        if (Visibility != Visibility.Visible)
        {
            Visibility = Visibility.Visible;
            Reposition();
        }
    }

    /// <summary>
    /// Em tela cheia: revela o dock ao encostar o mouse na borda inferior do
    /// monitor e o oculta de novo quando o mouse sai da borda e do dock.
    /// </summary>
    private void UpdateEdgeReveal()
    {
        if (!Native.GetCursorPos(out Native.POINT cursor)) return;

        int bottom = Native.GetMonitorBottomAtPoint(cursor);

        if (!_shownByEdge)
        {
            if (cursor.Y >= bottom - 3)
            {
                _shownByEdge = true;
                Visibility = Visibility.Visible;
                Reposition();
            }
            return;
        }

        // Já revelado: só esconde ao sair da faixa da borda E de fora do dock
        // (subir da borda até os ícones não deve escondê-lo no meio do caminho).
        bool insideDock = _hwnd != IntPtr.Zero &&
            Native.GetWindowRect(_hwnd, out Native.RECT rect) &&
            cursor.X >= rect.Left && cursor.X <= rect.Right &&
            cursor.Y >= rect.Top && cursor.Y <= rect.Bottom;

        if (!insideDock && cursor.Y < bottom - 14)
        {
            _shownByEdge = false;
            Visibility = Visibility.Hidden;
        }
    }

    // ------------------------------------------------------------------
    // Montagem dos itens
    // ------------------------------------------------------------------

    private void RefreshApps(bool force)
    {
        if (_refreshing || _closing) return;
        _refreshing = true;

        try
        {
            List<RunningApp> running = _windowService.GetRunningApps();
            var byKey = running.ToDictionary(r => r.Key, StringComparer.OrdinalIgnoreCase);

            var present = new HashSet<string>(byKey.Keys, StringComparer.OrdinalIgnoreCase);
            _runningOrder.RemoveAll(key => !present.Contains(key));
            foreach (RunningApp app in running)
            {
                if (!_runningOrder.Contains(app.Key, StringComparer.OrdinalIgnoreCase))
                    _runningOrder.Add(app.Key);
            }

            var items = new List<DockItem>();
            var itemKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedRunning = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IntPtr foreground = Native.GetForegroundWindow();

            foreach (PinnedApp pin in _config.Pinned)
            {
                if (string.IsNullOrWhiteSpace(pin.Path)) continue;

                ShortcutInfo shortcut = ShortcutResolver.Resolve(pin.Path);
                RunningApp? match = FindRunningForPin(pin, shortcut, running, usedRunning);

                if (match != null)
                    usedRunning.Add(match.Key);

                string key = "pin:" + pin.Identity;
                if (!itemKeys.Add(key)) continue;

                BrowserProfile? profile = ResolvePinProfile(pin, shortcut, match);
                AdoptPinProfile(pin, shortcut, profile, match);

                string name = profile != null
                    ? $"{profile.Browser} – {profile.DisplayName}"
                    : string.IsNullOrWhiteSpace(pin.Name)
                        ? Path.GetFileNameWithoutExtension(pin.Path)
                        : pin.Name;

                bool shortcutPath = IsShortcutFile(pin.Path);
                string? arguments = shortcutPath
                    ? null
                    : BrowserProfileService.ComposeArguments(
                        pin.Arguments, profile?.Directory, profile?.UserDataDirectory);

                var item = new DockItem
                {
                    Key = key,
                    Name = name,
                    LaunchPath = pin.Path,
                    LaunchArguments = arguments,
                    IconPath = pin.Path,
                    Aumid = !string.IsNullOrWhiteSpace(pin.Aumid) ? pin.Aumid : shortcut.Aumid ?? match?.Aumid,
                    IconWindow = match?.Windows.FirstOrDefault()?.Handle ?? IntPtr.Zero,
                    IsPinned = true,
                    Pin = pin,
                    ProfileDirectory = profile?.Directory,
                    UserDataDirectory = profile?.UserDataDirectory,
                    ProfileName = profile?.DisplayName,
                    ProfileBadge = profile?.Badge,
                    ProfileColor = profile?.BadgeColor,
                    Windows = match?.Windows ?? new List<AppWindow>()
                };

                item.IsActive = item.Windows.Any(w => w.Handle == foreground);
                items.Add(item);
            }

            foreach (string key in _runningOrder)
            {
                if (!byKey.TryGetValue(key, out RunningApp? app)) continue;
                if (usedRunning.Contains(app.Key)) continue;
                if (!itemKeys.Add(app.Key)) continue;

                BrowserProfile? profile = ProfileForRunning(app);
                var item = new DockItem
                {
                    Key = app.Key,
                    Name = app.Name,
                    LaunchPath = app.ExePath,
                    LaunchArguments = profile != null
                        ? BrowserProfileService.ComposeArguments(
                            null, profile.Directory, profile.UserDataDirectory)
                        : null,
                    IconPath = app.ExePath,
                    Aumid = app.Aumid,
                    IconWindow = app.Windows.FirstOrDefault()?.Handle ?? IntPtr.Zero,
                    IsPinned = false,
                    ProfileDirectory = profile?.Directory,
                    UserDataDirectory = profile?.UserDataDirectory,
                    ProfileName = profile?.DisplayName,
                    ProfileBadge = profile?.Badge,
                    ProfileColor = profile?.BadgeColor,
                    Windows = app.Windows
                };

                item.IsActive = item.Windows.Any(w => w.Handle == foreground);
                items.Add(item);
            }

            string signature = string.Join("|",
                items.Select(i => $"{i.Key}:{i.IsPinned}:{i.ProfileDirectory}:{i.ProfileName}"));
            _items.Clear();
            foreach (DockItem item in items)
                _items[item.Key] = item;

            if (force || signature != _signature)
            {
                RebuildSlots(items);
                _signature = signature;
            }
            else
            {
                UpdateSlots();
            }
        }
        catch (Exception ex)
        {
            AppConfig.Log("Falha ao atualizar o dock: " + ex);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private RunningApp? FindRunningForPin(PinnedApp pin, ShortcutInfo shortcut, List<RunningApp> running,
        HashSet<string> used)
    {
        string? target = shortcut.TargetPath;
        if (string.IsNullOrWhiteSpace(target) && !IsShortcutFile(pin.Path))
            target = pin.Path;

        string? aumid = !string.IsNullOrWhiteSpace(pin.Aumid) ? pin.Aumid : shortcut.Aumid;

        bool browserPin = BrowserProfileService.IsSupportedBrowser(target) ||
                          BrowserProfileService.IsSupportedBrowser(pin.Path);
        if (browserPin)
        {
            string? profileDirectory = pin.ProfileDirectory ??
                BrowserProfileService.ProfileDirectoryFromArguments(pin.Arguments) ??
                BrowserProfileService.ProfileDirectoryFromArguments(shortcut.Arguments);

            // Sem um perfil explícito o atalho é apenas um lançador: ele abre o
            // perfil padrão/último usado. Cada janela em execução continua sendo
            // um item independente, com seu próprio selo de perfil.
            if (string.IsNullOrWhiteSpace(profileDirectory)) return null;

            string? userData = pin.UserDataDirectory ??
                BrowserProfileService.UserDataDirectoryFromArguments(pin.Arguments) ??
                BrowserProfileService.UserDataDirectoryFromArguments(shortcut.Arguments);

            IEnumerable<RunningApp> candidates = running.Where(r =>
                !used.Contains(r.Key) &&
                r.ExePath != null &&
                PathsEqual(r.ExePath, target) &&
                string.Equals(r.ProfileDirectory, profileDirectory, StringComparison.OrdinalIgnoreCase));

            if (!string.IsNullOrWhiteSpace(userData))
            {
                candidates = candidates.Where(r =>
                    string.IsNullOrWhiteSpace(r.UserDataDirectory) ||
                    PathsEqual(r.UserDataDirectory, userData));
            }

            return candidates.FirstOrDefault();
        }

        // Aplicativos empacotados (WhatsApp, Terminal etc.) mudam o caminho a
        // cada atualização; o AUMID é a identidade estável. Navegadores ficam
        // de fora: todos os perfis do Chrome compartilham o AUMID "Chrome".
        if (!string.IsNullOrWhiteSpace(aumid))
        {
            RunningApp? byAumid = running.FirstOrDefault(r =>
                !used.Contains(r.Key) &&
                r.Aumid != null &&
                string.Equals(r.Aumid, aumid, StringComparison.OrdinalIgnoreCase));
            if (byAumid != null) return byAumid;
        }

        bool explorerShortcut = IsExplorerShortcut(pin, shortcut);
        if (string.IsNullOrEmpty(target) && explorerShortcut)
            target = ExplorerExe;

        if (!string.IsNullOrEmpty(target) && File.Exists(target))
        {
            string fullTarget = SafeFullPath(target);
            RunningApp? byPath = running.FirstOrDefault(r =>
                !used.Contains(r.Key) &&
                r.ExePath != null &&
                PathsEqual(r.ExePath, fullTarget));
            if (byPath != null) return byPath;
        }

        if (explorerShortcut)
        {
            RunningApp? explorer = running.FirstOrDefault(r =>
                !used.Contains(r.Key) &&
                r.ExePath != null &&
                PathsEqual(r.ExePath, ExplorerExe));
            if (explorer != null) return explorer;
        }

        // Atalhos de aplicativos da Store podem apontar para um executável
        // lançador diferente do processo que possui a janela. Compara a pasta
        // do pacote e, por último, o início do nome do executável.
        string? package = PackageName(target);
        if (package != null)
        {
            RunningApp? byPackage = running.FirstOrDefault(r =>
                !used.Contains(r.Key) &&
                r.ExePath != null &&
                r.ExePath.Contains(@"\WindowsApps\" + package, StringComparison.OrdinalIgnoreCase));
            if (byPackage != null) return byPackage;

            string stem = Path.GetFileNameWithoutExtension(target!);
            if (stem.Length >= 4)
            {
                return running.FirstOrDefault(r =>
                    !used.Contains(r.Key) &&
                    r.ExePath != null &&
                    Path.GetFileNameWithoutExtension(r.ExePath)
                        .StartsWith(stem, StringComparison.OrdinalIgnoreCase));
            }
        }

        return null;
    }

    private static bool IsShortcutFile(string? path) =>
        path != null &&
        (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ||
         path.EndsWith(".url", StringComparison.OrdinalIgnoreCase));

    private static string? PackageName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        const string marker = @"\WindowsApps\";
        int index = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return null;

        string rest = path[(index + marker.Length)..];
        int slash = rest.IndexOf('\\');
        string folder = slash > 0 ? rest[..slash] : rest;
        int underscore = folder.IndexOf('_');
        return (underscore > 0 ? folder[..underscore] : folder).ToLowerInvariant();
    }

    private static BrowserProfile? ProfileForRunning(RunningApp app)
    {
        if (!BrowserProfileService.IsSupportedBrowser(app.ExePath) ||
            string.IsNullOrWhiteSpace(app.ProfileDirectory))
            return null;

        string browser = BrowserProfileService.BrowserDisplayName(app.ExePath);
        string name = string.IsNullOrWhiteSpace(app.ProfileName)
            ? app.ProfileDirectory
            : app.ProfileName;

        return new BrowserProfile(
            browser,
            app.UserDataDirectory ?? "",
            app.ProfileDirectory,
            name,
            BrowserProfileService.BuildBadge(name, app.ProfileDirectory),
            BrowserProfileService.ColorForProfile(app.ProfileDirectory),
            0);
    }

    private static BrowserProfile? ResolvePinProfile(
        PinnedApp pin, ShortcutInfo shortcut, RunningApp? match)
    {
        string? exe = match?.ExePath ?? shortcut.TargetPath;
        if (!BrowserProfileService.IsSupportedBrowser(exe) &&
            BrowserProfileService.IsSupportedBrowser(pin.Path))
            exe = pin.Path;

        if (!BrowserProfileService.IsSupportedBrowser(exe)) return null;

        string? arguments = pin.Arguments ?? shortcut.Arguments;
        string? directory = pin.ProfileDirectory ??
            BrowserProfileService.ProfileDirectoryFromArguments(arguments) ??
            match?.ProfileDirectory;
        if (string.IsNullOrWhiteSpace(directory)) return null;

        string? userData = pin.UserDataDirectory ??
            BrowserProfileService.UserDataDirectoryFromArguments(arguments) ??
            match?.UserDataDirectory;

        string browser = BrowserProfileService.BrowserDisplayName(exe);
        string display = !string.IsNullOrWhiteSpace(match?.ProfileName)
            ? match.ProfileName
            : !string.IsNullOrWhiteSpace(pin.ProfileName)
                ? pin.ProfileName
                : BrowserProfileService.DisplayNameFor(userData, directory, browser);

        return new BrowserProfile(
            browser,
            userData ?? "",
            directory,
            display,
            BrowserProfileService.BuildBadge(display, directory),
            BrowserProfileService.ColorForProfile(directory),
            0);
    }

    private static void AdoptPinProfile(
        PinnedApp pin, ShortcutInfo shortcut, BrowserProfile? profile, RunningApp? match)
    {
        if (string.IsNullOrWhiteSpace(pin.Aumid))
            pin.Aumid = shortcut.Aumid ?? match?.Aumid;

        if (profile == null) return;

        pin.ProfileDirectory ??= profile.Directory;
        if (string.IsNullOrWhiteSpace(pin.UserDataDirectory) &&
            !string.IsNullOrWhiteSpace(profile.UserDataDirectory))
            pin.UserDataDirectory = profile.UserDataDirectory;
        pin.ProfileName ??= profile.DisplayName;
    }

    private static bool IsExplorerShortcut(PinnedApp pin, ShortcutInfo shortcut)
    {
        if (string.Equals(pin.Path, ExplorerExe, StringComparison.OrdinalIgnoreCase)) return true;
        if (pin.Path.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase)) return true;

        return pin.Name.Contains("file explorer", StringComparison.OrdinalIgnoreCase) ||
               pin.Name.Contains("explorador", StringComparison.OrdinalIgnoreCase) ||
               Path.GetFileNameWithoutExtension(pin.Path).Contains("explorer", StringComparison.OrdinalIgnoreCase) ||
               Path.GetFileNameWithoutExtension(pin.Path).Contains("explorador", StringComparison.OrdinalIgnoreCase);
    }

    private static string SafeFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd('\\');
        }
        catch
        {
            return path.TrimEnd('\\');
        }
    }

    private static bool PathsEqual(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        return string.Equals(SafeFullPath(a), SafeFullPath(b), StringComparison.OrdinalIgnoreCase);
    }

    private void RebuildSlots(List<DockItem> items)
    {
        StopMagnificationLoop();
        _pointerInsideDock = false;
        _magnifyRaisedSlot = null;

        AppsRow.Children.Clear();
        _slots.Clear();
        _slotsByKey.Clear();

        double slotWidth = _effectiveIconSize + 14;
        double slotHeight = _effectiveIconSize + 8;
        double x = 0;

        int count = items.Count;
        _magnifyScales = new double[count];
        _magnifyVelocities = new double[count];
        _magnifyCenters = new double[count];
        _magnifyHalves = new double[count];
        _magnifyRowWidth = count * slotWidth;
        _magnifyEdge = (slotWidth - _effectiveIconSize) / 2.0;

        double tooltipLift = Math.Ceiling(_effectiveIconSize * (_config.Magnification.MaxScale - 1.0)) + 10;

        int index = 0;
        foreach (DockItem item in items)
        {
            item.Icon ??= GetItemIcon(item);

            var slot = new IconSlot(item.Name, slotWidth, slotHeight, _effectiveIconSize)
            {
                Item = item,
                BaseCenter = x + slotWidth / 2.0
            };

            slot.SetIcon(item.Icon);
            slot.SetState(item.IsRunning, item.IsActive);
            ToolTipService.SetVerticalOffset(slot, -tooltipLift);
            WireSlot(slot);

            AppsRow.Children.Add(slot);
            _slots.Add(slot);
            _slotsByKey[item.Key] = slot;

            _magnifyCenters[index] = slot.BaseCenter;
            _magnifyHalves[index] = _effectiveIconSize / 2.0;
            _magnifyScales[index] = 1.0;

            x += slotWidth;
            index++;
        }
    }

    private ImageSource? GetItemIcon(DockItem item)
    {
        ImageSource? icon = _iconService.GetIcon(item.IconPath, item.Aumid, item.IconWindow);
        if (icon == null || string.IsNullOrWhiteSpace(item.ProfileBadge)) return icon;

        return _iconService.GetProfileBadge(
            icon,
            item.Key + "|" + item.ProfileDirectory,
            item.ProfileBadge,
            item.ProfileColor ?? BrowserProfileService.ColorForProfile(item.ProfileDirectory));
    }

    private void WireSlot(IconSlot slot)
    {
        slot.Clicked += (_, _) =>
        {
            if (slot.Item != null) OnItemClicked(slot.Item);
        };
        slot.RightClicked += (_, _) =>
        {
            if (slot.Item != null) ShowAppMenu(slot);
        };
        slot.MiddleClicked += (_, _) =>
        {
            if (slot.Item != null) Launch(slot.Item);
        };

        // Arrastar horizontalmente reposiciona o ícone fixado (ver OnSlotDrag*).
        // O MouseLeftButtonUp precisa de handledEventsToo: o handler interno
        // do IconSlot marca o evento como tratado ao disparar Clicked, e sem
        // isso o WPF pula os demais handlers de MouseLeftButtonUp do slot.
        slot.MouseLeftButtonDown += (_, e) => OnSlotDragMouseDown(slot, e);
        slot.MouseMove += (_, e) => OnSlotDragMouseMove(slot, e);
        slot.AddHandler(UIElement.MouseLeftButtonUpEvent,
            new MouseButtonEventHandler((_, e) => OnSlotDragMouseUp(slot, e)), true);
        slot.LostMouseCapture += (_, _) => CancelIconDrag(slot);
    }

    private void UpdateSlots()
    {
        foreach (IconSlot slot in _slots)
        {
            if (slot.Item == null) continue;
            if (!_items.TryGetValue(slot.Item.Key, out DockItem? item)) continue;

            slot.Item = item;
            slot.SetState(item.IsRunning, item.IsActive);
            slot.SetLabel(item.Name);

            if (item.Icon == null)
            {
                item.Icon = GetItemIcon(item);
                slot.SetIcon(item.Icon);
            }
        }
    }

    private void RefreshSoon()
    {
        if (_refreshSoonTimer == null) return;
        _refreshSoonTimer.Stop();
        _refreshSoonTimer.Start();
    }

    // ------------------------------------------------------------------
    // Ações dos itens
    // ------------------------------------------------------------------

    private void OnItemClicked(DockItem item)
    {
        // Soltar o ícone após arrastar não deve abrir/ativar o aplicativo: o
        // clique do mouse sobe dispara antes do MouseUp que finaliza o arrasto.
        if (_dragActive) return;

        if (item.Windows.Count == 0)
        {
            Launch(item);
            return;
        }

        IntPtr foreground = Native.GetForegroundWindow();
        bool active = item.Windows.Any(w => w.Handle == foreground);

        if (active)
        {
            foreach (AppWindow window in item.Windows)
                Native.MinimizeWindow(window.Handle);
        }
        else
        {
            AppWindow target = item.Windows.FirstOrDefault(w => !Native.IsIconic(w.Handle))
                               ?? item.Windows[0];
            Native.ActivateWindow(target.Handle);
        }

        RefreshSoon();
    }

    private void Launch(DockItem item)
    {
        if (string.IsNullOrWhiteSpace(item.LaunchPath) &&
            string.IsNullOrWhiteSpace(item.Aumid))
            return;

        try
        {
            var info = new ProcessStartInfo { UseShellExecute = true };

            // Aplicativos da Microsoft Store devem ser abertos pela identidade
            // do pacote. O caminho em WindowsApps muda a cada atualização e
            // nem sempre pode ser executado diretamente.
            if (!string.IsNullOrWhiteSpace(item.Aumid) && !IsShortcutFile(item.LaunchPath))
            {
                string aumid = item.Aumid.Trim();
                string argument = aumid.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
                    ? aumid
                    : "shell:AppsFolder\\" + aumid;

                info.FileName = ExplorerExe;
                info.Arguments = argument.Contains(' ') ? "\"" + argument + "\"" : argument;
            }
            else
            {
                info.FileName = item.LaunchPath!;
                if (!string.IsNullOrWhiteSpace(item.LaunchArguments))
                    info.Arguments = item.LaunchArguments;
            }

            Process.Start(info);
            RefreshSoon();
        }
        catch (Exception ex)
        {
            string target = item.Aumid ?? item.LaunchPath ?? "";
            AppConfig.Log($"Falha ao abrir '{target}': {ex}");
            MessageBox.Show(
                $"Não foi possível abrir:\n{target}\n\n{ex.Message}",
                "Dock", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ShowAppMenu(IconSlot slot)
    {
        DockItem? item = slot.Item;
        if (item == null) return;

        var menu = new ContextMenu
        {
            PlacementTarget = slot,
            Placement = PlacementMode.Top,
            VerticalOffset = -8
        };

        menu.Items.Add(new MenuItem { Header = Escape(item.Name), IsEnabled = false });

        if (item.Windows.Count > 1)
        {
            foreach (AppWindow window in item.Windows.Take(10))
            {
                string title = window.Title.Replace("_", "__");
                if (title.Length > 64) title = title[..61] + "…";

                var windowItem = new MenuItem { Header = title };
                IntPtr handle = window.Handle;
                windowItem.Click += (_, _) => Native.ActivateWindow(handle);
                menu.Items.Add(windowItem);
            }

            if (item.Windows.Count > 10)
                menu.Items.Add(new MenuItem { Header = $"… e mais {item.Windows.Count - 10}", IsEnabled = false });

            menu.Items.Add(new Separator());
        }

        if (item.Windows.Count > 0)
        {
            var bringToFront = new MenuItem { Header = "Trazer para frente" };
            bringToFront.Click += (_, _) => Native.ActivateWindow(item.Windows[0].Handle);
            menu.Items.Add(bringToFront);

            if (item.IsPinned)
            {
                var newWindow = new MenuItem { Header = "Nova janela" };
                newWindow.Click += (_, _) => Launch(item);
                menu.Items.Add(newWindow);
            }

            var closeAll = new MenuItem { Header = "Fechar todas as janelas" };
            closeAll.Click += (_, _) =>
            {
                foreach (AppWindow window in item.Windows)
                    Native.CloseWindow(window.Handle);
                RefreshSoon();
            };
            menu.Items.Add(closeAll);
        }
        else
        {
            var open = new MenuItem { Header = "Abrir" };
            open.Click += (_, _) => Launch(item);
            menu.Items.Add(open);
        }

        menu.Items.Add(new Separator());

        if (item.IsPinned && item.Pin != null)
        {
            var unpin = new MenuItem { Header = "Remover do dock" };
            unpin.Click += (_, _) => RemovePin(item.Pin);
            menu.Items.Add(unpin);

            var moveLeft = new MenuItem { Header = "Mover para a esquerda" };
            moveLeft.Click += (_, _) => MovePin(item.Pin, -1);
            menu.Items.Add(moveLeft);

            var moveRight = new MenuItem { Header = "Mover para a direita" };
            moveRight.Click += (_, _) => MovePin(item.Pin, 1);
            menu.Items.Add(moveRight);
        }
        else
        {
            var pin = new MenuItem { Header = "Fixar no dock" };
            pin.Click += (_, _) => PinItem(item);
            menu.Items.Add(pin);
        }

        OpenMenu(menu);
    }

    private static string Escape(string value) => value.Replace("_", "__");

    private void PinItem(DockItem item)
    {
        string? path = item.LaunchPath;
        if (string.IsNullOrWhiteSpace(path)) return;

        string? arguments = item.ProfileDirectory != null
            ? BrowserProfileService.ComposeArguments(
                item.LaunchArguments, item.ProfileDirectory, item.UserDataDirectory)
            : item.LaunchArguments;

        var pin = new PinnedApp
        {
            Name = item.Name,
            Path = path,
            Arguments = arguments,
            Aumid = item.Aumid,
            ProfileDirectory = item.ProfileDirectory,
            UserDataDirectory = item.UserDataDirectory,
            ProfileName = item.ProfileName
        };

        if (_config.Pinned.Any(p => string.Equals(p.Identity, pin.Identity,
                StringComparison.OrdinalIgnoreCase)))
            return;

        _config.Pinned.Add(pin);
        _config.Save();
        _signature = "";
        RefreshApps(force: true);
        _settings?.RefreshPinCount();
    }

    private void RemovePin(PinnedApp pin)
    {
        _config.Pinned.RemoveAll(p =>
            ReferenceEquals(p, pin) ||
            string.Equals(p.Identity, pin.Identity, StringComparison.OrdinalIgnoreCase));

        _config.Save();
        _signature = "";
        RefreshApps(force: true);
        _settings?.RefreshPinCount();
    }

    private void MovePin(PinnedApp pin, int delta)
    {
        int index = _config.Pinned.FindIndex(p =>
            ReferenceEquals(p, pin) ||
            string.Equals(p.Identity, pin.Identity, StringComparison.OrdinalIgnoreCase));
        int target = index + delta;
        if (index < 0 || target < 0 || target >= _config.Pinned.Count) return;

        (_config.Pinned[index], _config.Pinned[target]) = (_config.Pinned[target], _config.Pinned[index]);
        _config.Save();
        _signature = "";
        RefreshApps(force: true);
    }

    // ------------------------------------------------------------------
    // Arrastar para reposicionar ícones fixados
    // ------------------------------------------------------------------

    private const double DragThreshold = 6;

    private List<IconSlot> PinnedSlots() =>
        _slots.Where(s => s.Item is { IsPinned: true, Pin: not null }).ToList();

    private void OnSlotDragMouseDown(IconSlot slot, MouseButtonEventArgs e)
    {
        if (slot.Item is not { IsPinned: true, Pin: not null }) return;

        _dragSlot = slot;
        _dragStartPoint = e.GetPosition(AppsRow);
        _dragDeltaX = 0;
        _dragActive = false;
        slot.CaptureMouse();
    }

    private void OnSlotDragMouseMove(IconSlot slot, MouseEventArgs e)
    {
        if (_dragSlot != slot || e.LeftButton != MouseButtonState.Pressed) return;

        double delta = e.GetPosition(AppsRow).X - _dragStartPoint.X;

        if (!_dragActive)
        {
            if (Math.Abs(delta) < DragThreshold) return;
            BeginIconDrag(slot);
        }

        _dragDeltaX = ClampDragDelta(slot, delta);
        ApplyDragTransforms(slot, _dragDeltaX);
    }

    private void OnSlotDragMouseUp(IconSlot slot, MouseButtonEventArgs e)
    {
        if (_dragSlot != slot) return;

        bool reorder = _dragActive;
        double deltaX = _dragDeltaX;
        PinnedApp? pin = slot.Item?.Pin;

        // Limpa o estado antes de soltar a captura: o LostMouseCapture
        // disparado pela liberação não deve cancelar o drop já concluído.
        _dragSlot = null;
        _dragActive = false;
        _dragDeltaX = 0;
        ResetSlotTransforms();
        slot.Cursor = Cursors.Hand;
        if (slot.IsMouseCaptured) slot.ReleaseMouseCapture();

        if (reorder && pin != null)
            MovePinTo(pin, DragTargetIndex(slot, deltaX));
    }

    private void CancelIconDrag(IconSlot slot)
    {
        if (_dragSlot != slot) return;

        _dragSlot = null;
        _dragActive = false;
        _dragDeltaX = 0;
        ResetSlotTransforms();
        slot.Cursor = Cursors.Hand;
    }

    private void BeginIconDrag(IconSlot slot)
    {
        _dragActive = true;

        // Pausa a magnificação e devolve todos os slots ao tamanho normal
        // para o arrasto não brigar com as molas/escalas dela.
        StopMagnificationLoop();
        _pointerInsideDock = false;
        ResetSlotTransforms();

        slot.ScaleTransform.ScaleX = 1.12;
        slot.ScaleTransform.ScaleY = 1.12;
        slot.Cursor = Cursors.SizeAll;
    }

    private void ResetSlotTransforms()
    {
        foreach (IconSlot slot in _slots)
        {
            slot.ScaleTransform.ScaleX = 1;
            slot.ScaleTransform.ScaleY = 1;
            slot.TranslateTransform.X = 0;
        }
    }

    private double ClampDragDelta(IconSlot slot, double delta)
    {
        List<IconSlot> pinned = PinnedSlots();
        if (pinned.Count == 0) return 0;

        double center = Math.Clamp(slot.BaseCenter + delta,
            pinned[0].BaseCenter, pinned[^1].BaseCenter);
        return center - slot.BaseCenter;
    }

    /// <summary>Índice final entre os fixados para onde o centro arrastado aponta.</summary>
    private int DragTargetIndex(IconSlot slot, double deltaX)
    {
        List<IconSlot> pinned = PinnedSlots();
        int original = pinned.IndexOf(slot);
        double center = slot.BaseCenter + deltaX;

        int target = 0;
        for (int i = 0; i < pinned.Count; i++)
        {
            if (i == original) continue;
            if (pinned[i].BaseCenter < center) target++;
        }

        return target;
    }

    private void ApplyDragTransforms(IconSlot slot, double deltaX)
    {
        List<IconSlot> pinned = PinnedSlots();
        int original = pinned.IndexOf(slot);
        int target = DragTargetIndex(slot, deltaX);
        double slotWidth = slot.Width;

        // Vizinhos entre a posição original e a de destino abrem espaço
        // deslizando um slot para o lado do arrasto.
        foreach (IconSlot other in pinned)
        {
            if (ReferenceEquals(other, slot)) continue;

            int i = pinned.IndexOf(other);
            double shift = 0;
            if (original < target && i > original && i <= target) shift = -slotWidth;
            else if (target < original && i >= target && i < original) shift = slotWidth;
            other.TranslateTransform.X = shift;
        }

        slot.TranslateTransform.X = deltaX;
    }

    private void MovePinTo(PinnedApp pin, int targetIndex)
    {
        int index = _config.Pinned.FindIndex(p =>
            ReferenceEquals(p, pin) ||
            string.Equals(p.Identity, pin.Identity, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return;

        targetIndex = Math.Clamp(targetIndex, 0, _config.Pinned.Count - 1);
        if (targetIndex == index) return;

        _config.Pinned.RemoveAt(index);
        _config.Pinned.Insert(targetIndex, pin);
        _config.Save();
        _signature = "";
        RefreshApps(force: true);
    }

    public void ImportTaskbarPins()
    {
        List<PinnedApp> pins = PinImporter.ImportTaskbarPins();
        if (pins.Count == 0)
        {
            MessageBox.Show("Não encontrei atalhos fixados na barra de tarefas do Windows.",
                "Dock", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _config.Pinned = pins;
        _config.Seeded = true;
        _config.Save();
        _signature = "";
        RefreshApps(force: true);
        _settings?.RefreshPinCount();
    }

    private void AddPinFromFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        ShortcutInfo info = ShortcutResolver.Resolve(path);
        string? profileDirectory =
            BrowserProfileService.ProfileDirectoryFromArguments(info.Arguments);
        string? userDataDirectory =
            BrowserProfileService.UserDataDirectoryFromArguments(info.Arguments);

        string? profileName = null;
        string name = Path.GetFileNameWithoutExtension(path);

        if (profileDirectory != null)
        {
            string browser = BrowserProfileService.BrowserDisplayName(info.TargetPath ?? path);
            profileName = BrowserProfileService.DisplayNameFor(
                userDataDirectory, profileDirectory, browser);
            name = $"{browser} – {profileName}";
        }

        var pin = new PinnedApp
        {
            Name = name,
            Path = path,
            Aumid = info.Aumid,
            ProfileDirectory = profileDirectory,
            UserDataDirectory = userDataDirectory,
            ProfileName = profileName
        };

        if (_config.Pinned.Any(p => string.Equals(p.Identity, pin.Identity,
                StringComparison.OrdinalIgnoreCase)))
            return;

        _config.Pinned.Add(pin);
        _config.Save();
        _signature = "";
        RefreshApps(force: true);
        _settings?.RefreshPinCount();
    }

    // ------------------------------------------------------------------
    // Menu Iniciar, relógio, bateria
    // ------------------------------------------------------------------

    private void Start_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Native.OpenStartMenu();
    }

    private void Start_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Native.OpenPowerUserMenu();
    }

    private void Clock_Click(object? sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Native.OpenNotificationCenter();
    }

    private void Battery_Click(object? sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:batterysaver") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppConfig.Log("Falha ao abrir as configurações de bateria: " + ex.Message);
        }
    }

    private void AnimateStart(double to)
    {
        var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        StartScale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        StartScale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    // ------------------------------------------------------------------
    // Rede e volume
    // ------------------------------------------------------------------

    private void Wifi_Click(object? sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Native.OpenQuickSettings();
    }

    private void Volume_Click(object? sender, MouseButtonEventArgs e)
    {
        e.Handled = true;

        if (VolumePopup.IsOpen)
        {
            VolumePopup.IsOpen = false;
            return;
        }

        UpdateSystemIcons(refreshWifi: false);

        _updatingVolume = true;
        VolumeSlider.Value = _volumePercent;
        _updatingVolume = false;

        VolumeFlyoutValue.Text = _muted ? "Mudo" : _volumePercent + "%";
        MuteButton.Content = _muted ? "Ativar som" : "Silenciar";
        VolumePopup.IsOpen = true;
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingVolume) return;

        int percent = (int)Math.Round(e.NewValue);
        _audio.SetPercent(percent);

        _volumePercent = percent;
        _muted = false;
        VolumeFlyoutValue.Text = percent + "%";
        MuteButton.Content = "Silenciar";
        _systemTrayVm.SetVolume(percent, false, _audio.IsAvailable);
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        _audio.ToggleMute();
        UpdateSystemIcons(refreshWifi: false);
        VolumeFlyoutValue.Text = _muted ? "Mudo" : _volumePercent + "%";
        MuteButton.Content = _muted ? "Ativar som" : "Silenciar";
    }

    private void OpenMenu(ContextMenu menu)
    {
        if (_openMenu is { IsOpen: true } previous && !ReferenceEquals(previous, menu))
            previous.IsOpen = false;

        _openMenu = menu;

        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_openMenu, menu)) _openMenu = null;
            if (_openMenu == null) _popupWatchTimer?.Stop();
        };

        menu.IsOpen = true;
        _popupWatchTimer?.Start();
    }

    private void CloseMenu()
    {
        ContextMenu? menu = _openMenu;
        _openMenu = null;
        if (menu is { IsOpen: true }) menu.IsOpen = false;
    }

    private void WatchPopupClicks()
    {
        if (_openMenu == null)
        {
            _popupWatchTimer?.Stop();
            return;
        }

        bool down = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0;

        if (down && !_leftWasDown && !IsCursorOverMenu())
            CloseMenu();

        _leftWasDown = down;

        if (_openMenu == null)
            _popupWatchTimer?.Stop();
    }

    private bool IsCursorOverMenu()
    {
        ContextMenu? menu = _openMenu;
        if (menu == null || !menu.IsOpen || menu.ActualWidth <= 0 || menu.ActualHeight <= 0)
            return false;

        if (!Native.GetCursorPos(out Native.POINT point)) return false;

        Point origin = menu.PointToScreen(new Point(0, 0));
        return new Rect(origin, menu.RenderSize).Contains(point.X, point.Y);
    }

    // ------------------------------------------------------------------
    // Ampliação estilo macOS
    // ------------------------------------------------------------------

    private void DockChrome_MouseMove(object sender, MouseEventArgs e)
    {
        // Durante o arrasto para reposicionar, a magnificação fica pausada.
        if (_dragSlot != null) return;

        if (_slots.Count == 0 || _magnifyScales.Length != _slots.Count) return;

        Point point = e.GetPosition(AppsRow);
        bool inside = point.X >= 0 && point.X <= _magnifyRowWidth;

        if (inside)
        {
            if (!_pointerInsideDock)
            {
                _pointerX = point.X;
                _pointerTargetX = point.X;
                _lastMagnifyFrameTicks = 0;
            }

            _pointerTargetX = point.X;
            _pointerInsideDock = true;
        }
        else
        {
            _pointerInsideDock = false;
        }

        StartMagnificationLoop();
    }

    private void DockChrome_MouseLeave(object sender, MouseEventArgs e)
    {
        _pointerInsideDock = false;
        StartMagnificationLoop();
    }

    private void StartMagnificationLoop()
    {
        if (_dragSlot != null) return;
        if (_magnifyRendering || _slots.Count == 0) return;

        _lastMagnifyFrameTicks = 0;
        _magnifyRendering = true;
        CompositionTarget.Rendering += OnMagnificationFrame;
    }

    private void StopMagnificationLoop()
    {
        if (!_magnifyRendering) return;

        _magnifyRendering = false;
        CompositionTarget.Rendering -= OnMagnificationFrame;
    }

    private void OnMagnificationFrame(object? sender, EventArgs e)
    {
        if (!_magnifyRendering) return;

        int count = _slots.Count;
        if (count == 0 || _magnifyScales.Length != count)
        {
            StopMagnificationLoop();
            return;
        }

        MagnificationOptions options = _config.Magnification;

        long now = Environment.TickCount64;
        double dt = _lastMagnifyFrameTicks == 0
            ? 1.0 / 60.0
            : (now - _lastMagnifyFrameTicks) / 1000.0;
        _lastMagnifyFrameTicks = now;
        dt = Math.Clamp(dt, 0.001, 0.05);

        if (_pointerInsideDock)
            _pointerX += (_pointerTargetX - _pointerX) * (1.0 - Math.Exp(-dt * options.PointerSmoothing));

        double maxScale = options.MaxScale;
        double radius = options.InfluenceRadius;
        double pointer = _pointerX;

        bool moving = false;
        int nearestIndex = -1;
        double nearestDistance = double.MaxValue;

        for (int i = 0; i < count; i++)
        {
            IconSlot slot = _slots[i];
            double target = 1.0;

            if (_pointerInsideDock)
            {
                double distance = Math.Abs(pointer - _magnifyCenters[i]);
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearestIndex = i;
                }

                if (distance < radius)
                {
                    // Cosseno: 1 no centro do ícone e 0 na borda do raio de influência.
                    double t = distance / radius;
                    double falloff = 0.5 * (1.0 + Math.Cos(Math.PI * t));
                    target = 1.0 + (maxScale - 1.0) * falloff;
                }
            }

            double scale = _magnifyScales[i];
            double velocity = _magnifyVelocities[i];

            // Mola semi-implícita em passos pequenos, estável em qualquer taxa de quadros.
            int steps = Math.Max(1, (int)Math.Ceiling(dt / 0.004));
            double h = dt / steps;
            for (int step = 0; step < steps; step++)
            {
                double acceleration = (target - scale) * options.SpringStiffness - velocity * options.SpringDamping;
                velocity += acceleration * h;
                scale += velocity * h;
            }

            if (scale < 1.0)
            {
                scale = 1.0;
                if (velocity < 0) velocity = 0;
            }
            else if (scale > maxScale + 0.02)
            {
                scale = maxScale + 0.02;
                if (velocity > 0) velocity = 0;
            }

            if (Math.Abs(scale - target) < 0.0005 && Math.Abs(velocity) < 0.005)
            {
                scale = target;
                velocity = 0;
            }

            if (Math.Abs(scale - _magnifyScales[i]) > 0.0001)
            {
                _magnifyScales[i] = scale;
                slot.ScaleTransform.ScaleX = scale;
                slot.ScaleTransform.ScaleY = scale;
            }

            _magnifyVelocities[i] = velocity;

            if (Math.Abs(scale - target) > 0.0005 || Math.Abs(velocity) > 0.005)
                moving = true;
        }

        // Redistribuição horizontal: a fileira mantém a largura original,
        // os ícones crescem e os espaços diminuem, sem sobreposição.
        double iconsWidth = 0;
        for (int i = 0; i < count; i++)
            iconsWidth += _magnifyHalves[i] * 2.0 * _magnifyScales[i];

        double gap = count > 1
            ? (_magnifyRowWidth - 2.0 * _magnifyEdge - iconsWidth) / (count - 1)
            : 0;
        if (gap < options.Gap) gap = options.Gap;

        double totalWidth = iconsWidth + gap * (count - 1);
        double cursor = (_magnifyRowWidth - totalWidth) / 2.0;

        for (int i = 0; i < count; i++)
        {
            double width = _magnifyHalves[i] * 2.0 * _magnifyScales[i];
            double center = cursor + width / 2.0;
            cursor += width + gap;

            double shift = center - _magnifyCenters[i];

            TranslateTransform translate = _slots[i].TranslateTransform;
            if (Math.Abs(translate.X - shift) > 0.01)
                translate.X = shift;
        }

        // O ícone sob o cursor fica na frente dos vizinhos.
        IconSlot? raised = _pointerInsideDock && nearestIndex >= 0 ? _slots[nearestIndex] : null;
        if (!ReferenceEquals(raised, _magnifyRaisedSlot))
        {
            if (_magnifyRaisedSlot != null)
                Panel.SetZIndex(_magnifyRaisedSlot, 0);
            if (raised != null)
                Panel.SetZIndex(raised, 10);
            _magnifyRaisedSlot = raised;
        }

        bool pointerSettled = !_pointerInsideDock ||
            Math.Abs(_pointerX - _pointerTargetX) < 0.05;

        if (moving || !pointerSettled) return;

        if (!_pointerInsideDock)
        {
            for (int i = 0; i < count; i++)
            {
                _magnifyScales[i] = 1.0;
                _magnifyVelocities[i] = 0;
                _slots[i].ScaleTransform.ScaleX = 1.0;
                _slots[i].ScaleTransform.ScaleY = 1.0;
                _slots[i].TranslateTransform.X = 0;
            }

            if (_magnifyRaisedSlot != null)
            {
                Panel.SetZIndex(_magnifyRaisedSlot, 0);
                _magnifyRaisedSlot = null;
            }
        }

        StopMagnificationLoop();
    }

    // ------------------------------------------------------------------
    // Menu do dock
    // ------------------------------------------------------------------

    private void DockChrome_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;

        var menu = new ContextMenu
        {
            PlacementTarget = DockBar,
            Placement = PlacementMode.Top,
            VerticalOffset = -6
        };

        var settings = new MenuItem { Header = "Configurações do Dock…" };
        settings.Click += (_, _) => OpenSettings();
        menu.Items.Add(settings);

        var import = new MenuItem { Header = "Importar fixados da barra de tarefas" };
        import.Click += (_, _) => ImportTaskbarPins();
        menu.Items.Add(import);

        menu.Items.Add(new Separator());

        var hideTaskbar = new MenuItem
        {
            Header = "Ocultar a barra de tarefas do Windows",
            IsCheckable = true,
            IsChecked = _config.HideWindowsTaskbar
        };
        hideTaskbar.Click += (_, _) =>
        {
            _config.HideWindowsTaskbar = !_config.HideWindowsTaskbar;
            _config.Save();
            ApplyConfig();
            _settings?.SyncFromConfig();
        };
        menu.Items.Add(hideTaskbar);

        var dodge = new MenuItem
        {
            Header = "Janelas maximizadas acima do dock",
            IsCheckable = true,
            IsChecked = _config.DodgeWindows
        };
        dodge.Click += (_, _) =>
        {
            _config.DodgeWindows = !_config.DodgeWindows;
            _config.Save();
            ApplyConfig();
            _settings?.SyncFromConfig();
        };
        menu.Items.Add(dodge);

        var powerMenu = new MenuItem { Header = "Menu de energia (Win+X)" };
        powerMenu.Click += (_, _) => Native.OpenPowerUserMenu();
        menu.Items.Add(powerMenu);

        menu.Items.Add(new Separator());

        var exit = new MenuItem { Header = "Sair do Dock" };
        exit.Click += (_, _) => Close();
        menu.Items.Add(exit);

        OpenMenu(menu);
    }

    private void OpenSettings()
    {
        if (_settings != null)
        {
            _settings.Activate();
            return;
        }

        _settings = new SettingsWindow(_config, this);
        _settings.Closed += (_, _) => _settings = null;
        _settings.Show();
        _settings.Activate();
    }

    public void ShowSettings() => OpenSettings();

    // ------------------------------------------------------------------
    // Arrastar e soltar atalhos no dock
    // ------------------------------------------------------------------

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;

        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;

        foreach (string file in files)
        {
            string ext = Path.GetExtension(file);
            if (!ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) &&
                !ext.Equals(".exe", StringComparison.OrdinalIgnoreCase))
                continue;

            AddPinFromFile(file);
        }
    }
}

