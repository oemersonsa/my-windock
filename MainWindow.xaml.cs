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
    private const string DockDragFormat = "Dock.Internal.Pin";

    private readonly AppConfig _config;
    private readonly WindowService _windowService = new();
    private readonly IconService _iconService = new();
    private readonly AudioService _audio = new();
    private readonly WlanService _wlan = new();

    private readonly List<IconSlot> _slots = new();
    private readonly List<IconSlot> _drawerSlots = new();
    private readonly List<double> _slotVelocities = new();
    private readonly Dictionary<string, IconSlot> _slotsByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DockItem> _items = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _runningOrder = new();

    private DispatcherTimer? _tickTimer;
    private DispatcherTimer? _magnifyTimer;
    private DispatcherTimer? _refreshSoonTimer;
    private DispatcherTimer? _drawerWatchTimer;
    private bool _leftWasDown;
    private SettingsWindow? _settings;

    private static bool _watchdogStarted;
    private static readonly object WatchdogLock = new();

    private IntPtr _hwnd;
    private bool _closing;
    private bool _taskbarHiddenByUs;
    private bool _refreshing;
    private string _signature = "";
    private double _pointerTargetX = -10000;
    private double _pointerSmoothX = -10000;
    private bool _pointerInside;
    private long _lastMagnifyTicks;
    private double _effectiveIconSize = 38;
    private IconSlot? _raisedSlot;
    private int _systemTickCounter;
    private bool _suppressClick;
    private int _hiddenCount;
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
        DockChrome.MouseMove += DockChrome_MouseMove;
        DockChrome.MouseLeave += DockChrome_MouseLeave;
        VolumeSlider.ValueChanged += VolumeSlider_ValueChanged;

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

        _magnifyTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _magnifyTimer.Tick += (_, _) => UpdateMagnification();

        _refreshSoonTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _refreshSoonTimer.Tick += (_, _) =>
        {
            _refreshSoonTimer.Stop();
            RefreshApps(force: false);
        };

        // Fecha a gaveta quando o usuário clica fora dela e fora do dock.
        _drawerWatchTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(55)
        };
        _drawerWatchTimer.Tick += (_, _) => WatchDrawerClicks();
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
        _tickTimer?.Stop();
        _magnifyTimer?.Stop();
        _refreshSoonTimer?.Stop();
        _drawerWatchTimer?.Stop();
        _config.Save();

        if (_settings != null)
        {
            _settings.Close();
            _settings = null;
        }

        VolumePopup.IsOpen = false;
        DrawerPopup.IsOpen = false;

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
        _effectiveIconSize = Math.Clamp(_config.IconSize, 20, Math.Max(20, height - 16));

        // Espaço transparente acima do dock para o ícone ampliado não ser cortado.
        double headroom = Math.Max(18, Math.Ceiling(_effectiveIconSize * 0.45));
        Height = height + headroom;
        DockChrome.Height = height;
        DockChrome.CornerRadius = new CornerRadius(Math.Min(18, height / 3.2));
        StartSlot.Height = Math.Min(46, height - 6);

        Color tint = ParseColor(_config.TintColor, Color.FromRgb(28, 28, 31));
        byte alpha = (byte)Math.Round(Math.Clamp(_config.BackgroundOpacity, 0, 1) * 255);
        DockChrome.Background = new SolidColorBrush(Color.FromArgb(alpha, tint.R, tint.G, tint.B));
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

        if (!_pointerInside)
            Reposition();
    }

    private bool _updatingVolume;

    private void UpdateSystemIcons(bool refreshWifi)
    {
        // Volume
        if (_audio.IsAvailable)
        {
            (int percent, bool muted) = _audio.GetState();
            _volumePercent = percent;
            _muted = muted;

            VolumeWaves.Visibility = muted || percent == 0 ? Visibility.Collapsed : Visibility.Visible;
            VolumeBlock.ToolTip = muted
                ? $"Volume: mudo ({percent}%) — clique para ajustar"
                : $"Volume: {percent}% — clique para ajustar";

            if (!VolumePopup.IsOpen)
            {
                _updatingVolume = true;
                VolumeSlider.Value = percent;
                _updatingVolume = false;
                VolumeFlyoutValue.Text = muted ? "Mudo" : percent + "%";
                MuteButton.Content = muted ? "Ativar som" : "Silenciar";
            }
        }
        else
        {
            VolumeBlock.Visibility = Visibility.Collapsed;
        }

        // Idioma / teclado
        KeyboardService.KeyboardInfo keyboard = KeyboardService.GetCurrent();
        LanguageText.Text = keyboard.Code;
        LanguageBlock.ToolTip = $"{keyboard.DisplayName} — clique para alternar (Win+Espaço)";

        // Wi-Fi
        if (refreshWifi || !_wifiChecked)
        {
            _wifi = _wlan.GetState();
            _wifiChecked = true;
        }

        WifiBlock.Visibility = _wifi.HasWifi ? Visibility.Visible : Visibility.Collapsed;
        if (_wifi.HasWifi)
        {
            WifiIcon.Opacity = _wifi.Connected ? 1.0 : 0.45;

            if (!_wifi.Connected)
                WifiBlock.ToolTip = "Wi-Fi desconectado — clique para abrir as redes";
            else if (_wifi.SignalPercent >= 0)
                WifiBlock.ToolTip = string.IsNullOrWhiteSpace(_wifi.Ssid)
                    ? $"Wi-Fi conectado ({_wifi.SignalPercent}%) — clique para abrir as redes"
                    : $"Wi-Fi: {_wifi.Ssid} ({_wifi.SignalPercent}%) — clique para abrir as redes";
            else
                WifiBlock.ToolTip = string.IsNullOrWhiteSpace(_wifi.Ssid)
                    ? "Wi-Fi conectado — clique para abrir as redes"
                    : $"Wi-Fi: {_wifi.Ssid} — clique para abrir as redes";
        }
    }

    private void UpdateClockAndBattery()
    {
        DateTime now = DateTime.Now;
        ClockText.Text = now.ToString("HH:mm", CultureInfo.CurrentCulture);

        string date = now.ToString("ddd, dd/MM", CultureInfo.CurrentCulture).Replace(".", string.Empty);
        DateText.Text = date;
        ClockBlock.ToolTip = now.ToString("dddd, d 'de' MMMM 'de' yyyy", CultureInfo.CurrentCulture);

        Native.BatteryInfo battery = Native.GetBattery();
        if (!battery.Available)
        {
            BatteryBlock.Visibility = Visibility.Collapsed;
            return;
        }

        BatteryBlock.Visibility = Visibility.Visible;
        BatteryText.Text = battery.Percent + "%";

        const double innerWidth = 14.2;
        BatteryFill.Width = Math.Max(1.4, innerWidth * Math.Clamp(battery.Percent, 3, 100) / 100.0);

        Color fillColor = battery.Charging
            ? Color.FromRgb(0x8C, 0xE3, 0x6F)
            : battery.Percent <= 10
                ? Color.FromRgb(0xFF, 0x6B, 0x6B)
                : battery.Percent <= 20
                    ? Color.FromRgb(0xFF, 0xB4, 0x54)
                    : Color.FromArgb(0xD9, 0xFF, 0xFF, 0xFF);

        BatteryFill.Background = new SolidColorBrush(fillColor);

        string tooltip = $"Bateria: {battery.Percent}%";
        if (battery.Charging) tooltip += " (carregando)";
        else if (battery.OnAc) tooltip += " (na tomada)";
        BatteryBlock.ToolTip = tooltip;
    }

    private void UpdateFullscreenVisibility()
    {
        if (!_config.AutoHideFullscreen)
        {
            if (Visibility != Visibility.Visible) Visibility = Visibility.Visible;
            return;
        }

        bool fullscreen = Native.IsForegroundFullscreen(_hwnd, Environment.ProcessId);
        if (fullscreen)
        {
            if (Visibility == Visibility.Visible) Visibility = Visibility.Hidden;
        }
        else if (Visibility != Visibility.Visible)
        {
            Visibility = Visibility.Visible;
            Reposition();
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
            var hiddenItems = new List<DockItem>();
            var itemKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedRunning = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IntPtr foreground = Native.GetForegroundWindow();

            foreach (PinnedApp pin in _config.Pinned)
            {
                if (string.IsNullOrWhiteSpace(pin.Path)) continue;

                string key = "pin:" + pin.Path.ToLowerInvariant();
                if (!itemKeys.Add(key)) continue;

                ShortcutInfo shortcut = ShortcutResolver.Resolve(pin.Path);
                RunningApp? match = FindRunningForPin(pin, shortcut, running, usedRunning);

                if (match != null)
                    usedRunning.Add(match.Key);

                var item = new DockItem
                {
                    Key = key,
                    Name = string.IsNullOrWhiteSpace(pin.Name)
                        ? Path.GetFileNameWithoutExtension(pin.Path)
                        : pin.Name,
                    LaunchPath = pin.Path,
                    LaunchArguments = pin.Arguments,
                    IconPath = pin.Path,
                    Aumid = shortcut.Aumid,
                    IconWindow = match?.Windows.FirstOrDefault()?.Handle ?? IntPtr.Zero,
                    IsPinned = true,
                    Pin = pin,
                    Windows = match?.Windows ?? new List<AppWindow>()
                };

                item.IsActive = item.Windows.Any(w => w.Handle == foreground);

                if (pin.Hidden)
                    hiddenItems.Add(item);
                else
                    items.Add(item);
            }

            foreach (string key in _runningOrder)
            {
                if (!byKey.TryGetValue(key, out RunningApp? app)) continue;
                if (usedRunning.Contains(app.Key)) continue;
                if (!itemKeys.Add(app.Key)) continue;

                var item = new DockItem
                {
                    Key = app.Key,
                    Name = app.Name,
                    LaunchPath = app.ExePath,
                    IconPath = app.ExePath,
                    Aumid = app.Aumid,
                    IconWindow = app.Windows.FirstOrDefault()?.Handle ?? IntPtr.Zero,
                    IsPinned = false,
                    Windows = app.Windows
                };

                item.IsActive = item.Windows.Any(w => w.Handle == foreground);
                items.Add(item);
            }

            string signature = string.Join("|",
                items.Concat(hiddenItems).Select(i => $"{i.Key}:{i.IsPinned}:{i.IsHidden}"));
            _items.Clear();
            foreach (DockItem item in items.Concat(hiddenItems))
                _items[item.Key] = item;

            _hiddenCount = hiddenItems.Count;
            UpdateDrawerBadge();

            if (force || signature != _signature)
            {
                AppConfig.Log("Itens: " + string.Join(", ",
                    items.Concat(hiddenItems).Select(i => i.Name + (i.IsHidden ? " [gaveta]" : ""))));
                RebuildSlots(items);
                RebuildDrawer(hiddenItems);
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
        string? aumid = shortcut.Aumid;
        bool explorerShortcut = IsExplorerShortcut(pin, shortcut);

        // Navegadores com perfis: o atalho fixado serve apenas para abrir;
        // cada janela em execução vira um item separado no dock.
        if (WindowService.IsPerWindowApp(target) || WindowService.IsPerWindowApp(pin.Path))
            return null;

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

        if (!string.IsNullOrEmpty(aumid))
        {
            RunningApp? byAumid = running.FirstOrDefault(r =>
                !used.Contains(r.Key) &&
                r.Aumid != null &&
                string.Equals(r.Aumid, aumid, StringComparison.OrdinalIgnoreCase));
            if (byAumid != null) return byAumid;
        }

        if (explorerShortcut)
        {
            return running.FirstOrDefault(r =>
                !used.Contains(r.Key) &&
                r.ExePath != null &&
                PathsEqual(r.ExePath, ExplorerExe));
        }

        return null;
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
        AppsRow.Children.Clear();
        _slots.Clear();
        _slotsByKey.Clear();
        _slotVelocities.Clear();
        _raisedSlot = null;

        double slotWidth = _effectiveIconSize + 14;
        double slotHeight = _effectiveIconSize + 8;
        double x = 0;

        foreach (DockItem item in items)
        {
            item.Icon ??= _iconService.GetIcon(item.IconPath, item.Aumid, item.IconWindow);

            var slot = new IconSlot(item.Name, slotWidth, slotHeight, _effectiveIconSize)
            {
                Item = item,
                BaseCenter = x + slotWidth / 2.0
            };

            slot.SetIcon(item.Icon);
            slot.SetState(item.IsRunning, item.IsActive);
            WireSlot(slot, hideWhenDragged: true);

            AppsRow.Children.Add(slot);
            _slots.Add(slot);
            _slotVelocities.Add(0);
            _slotsByKey[item.Key] = slot;
            x += slotWidth;
        }
    }

    private void RebuildDrawer(List<DockItem> hiddenItems)
    {
        DrawerRow.Children.Clear();
        _drawerSlots.Clear();

        const double iconSize = 28;
        double slotWidth = iconSize + 12;

        foreach (DockItem item in hiddenItems)
        {
            item.Icon ??= _iconService.GetIcon(item.IconPath, item.Aumid, item.IconWindow);

            var slot = new IconSlot(item.Name, slotWidth, iconSize + 6, iconSize)
            {
                Item = item
            };

            slot.SetIcon(item.Icon);
            slot.SetState(item.IsRunning, item.IsActive);
            WireSlot(slot, hideWhenDragged: false);

            DrawerRow.Children.Add(slot);
            _drawerSlots.Add(slot);
            _slotsByKey[item.Key] = slot;
        }

        if (DrawerPopup.IsOpen) CenterDrawer();
    }

    private void WireSlot(IconSlot slot, bool hideWhenDragged)
    {
        slot.Clicked += (_, _) =>
        {
            CloseDrawer();
            if (slot.Item != null && !_suppressClick) OnItemClicked(slot.Item);
        };
        slot.RightClicked += (_, _) =>
        {
            CloseDrawer();
            if (slot.Item != null) ShowAppMenu(slot);
        };
        slot.MiddleClicked += (_, _) =>
        {
            if (slot.Item != null) Launch(slot.Item);
        };

        Point start = new(-100, -100);
        bool dragging = false;

        slot.PreviewMouseLeftButtonDown += (_, e) =>
        {
            start = e.GetPosition(slot);
            dragging = false;
        };

        slot.MouseMove += (_, e) =>
        {
            if (dragging || slot.Item == null) return;
            if (e.LeftButton != MouseButtonState.Pressed) return;

            Point pos = e.GetPosition(slot);
            if (Math.Abs(pos.X - start.X) < 8 && Math.Abs(pos.Y - start.Y) < 8) return;

            dragging = true;
            StartPinDrag(slot, hideWhenDragged);
        };
    }

    private sealed record PinDragPayload(string Kind, string? Path, string? Name);

    private void StartPinDrag(IconSlot slot, bool hide)
    {
        DockItem? item = slot.Item;
        if (item == null) return;

        PinDragPayload payload;

        if (item.Pin != null)
            payload = new PinDragPayload(hide ? "hide" : "show", item.Pin.Path, item.Name);
        else if (hide && !string.IsNullOrWhiteSpace(item.LaunchPath))
            payload = new PinDragPayload("newhide", item.LaunchPath, item.Name);
        else
            return;

        // Ao arrastar um ícone visível, a gaveta abre para servir de alvo.
        if (hide && !DrawerPopup.IsOpen)
            OpenDrawer();

        _suppressClick = true;

        try
        {
            DragDrop.DoDragDrop(slot, new DataObject(DockDragFormat, payload), DragDropEffects.Move);
        }
        finally
        {
            Dispatcher.BeginInvoke(new Action(() => _suppressClick = false),
                DispatcherPriority.Background);
        }
    }

    private void UpdateSlots()
    {
        UpdateSlotList(_slots);
        UpdateSlotList(_drawerSlots);
    }

    private void UpdateSlotList(List<IconSlot> slots)
    {
        foreach (IconSlot slot in slots)
        {
            if (slot.Item == null) continue;
            if (!_items.TryGetValue(slot.Item.Key, out DockItem? item)) continue;

            slot.Item = item;
            slot.SetState(item.IsRunning, item.IsActive);
            slot.SetLabel(item.Name);
        }
    }

    private void UpdateDrawerBadge()
    {
        DrawerBadge.Visibility = _hiddenCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        DrawerBadgeText.Text = _hiddenCount > 9 ? "9+" : _hiddenCount.ToString();
        DrawerCount.Text = _hiddenCount == 1 ? "1 item" : $"{_hiddenCount} itens";
        DrawerToggle.ToolTip = _hiddenCount == 0
            ? "Ícones ocultos (arraste um ícone para cá)"
            : $"Ícones ocultos: {_hiddenCount} (arraste para cá ou de volta ao dock)";
    }

    private void HidePin(PinDragPayload payload)
    {
        if (string.IsNullOrWhiteSpace(payload.Path)) return;

        PinnedApp? pin = _config.Pinned.FirstOrDefault(p =>
            string.Equals(p.Path, payload.Path, StringComparison.OrdinalIgnoreCase));

        if (pin == null && payload.Kind == "newhide")
        {
            pin = new PinnedApp
            {
                Name = string.IsNullOrWhiteSpace(payload.Name)
                    ? Path.GetFileNameWithoutExtension(payload.Path)
                    : payload.Name,
                Path = payload.Path
            };
            _config.Pinned.Add(pin);
        }

        if (pin == null) return;

        pin.Hidden = true;
        _config.Save();
        _signature = "";
        RefreshApps(force: true);
        _settings?.RefreshPinCount();
    }

    private void ShowPin(PinnedApp pin)
    {
        pin.Hidden = false;
        _config.Save();
        _signature = "";
        RefreshApps(force: true);
        _settings?.RefreshPinCount();
    }

    private void ShowAllHidden()
    {
        bool changed = false;

        foreach (PinnedApp pin in _config.Pinned)
        {
            if (!pin.Hidden) continue;
            pin.Hidden = false;
            changed = true;
        }

        if (!changed) return;

        _config.Save();
        _signature = "";
        RefreshApps(force: true);
        _settings?.RefreshPinCount();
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
        if (string.IsNullOrWhiteSpace(item.LaunchPath)) return;

        try
        {
            var info = new ProcessStartInfo
            {
                FileName = item.LaunchPath,
                UseShellExecute = true
            };

            if (!string.IsNullOrWhiteSpace(item.LaunchArguments))
                info.Arguments = item.LaunchArguments;

            Process.Start(info);
            RefreshSoon();
        }
        catch (Exception ex)
        {
            AppConfig.Log($"Falha ao abrir '{item.LaunchPath}': {ex}");
            MessageBox.Show(
                $"Não foi possível abrir:\n{item.LaunchPath}\n\n{ex.Message}",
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

            if (item.Pin.Hidden)
            {
                var show = new MenuItem { Header = "Mostrar no dock" };
                show.Click += (_, _) => ShowPin(item.Pin);
                menu.Items.Add(show);
            }
            else
            {
                var hide = new MenuItem { Header = "Mover para a gaveta" };
                hide.Click += (_, _) => HidePin(new PinDragPayload("hide", item.Pin.Path, item.Name));
                menu.Items.Add(hide);
            }
        }
        else
        {
            var pin = new MenuItem { Header = "Fixar no dock" };
            pin.Click += (_, _) => PinItem(item);
            menu.Items.Add(pin);
        }

        menu.IsOpen = true;
    }

    private static string Escape(string value) => value.Replace("_", "__");

    private void PinItem(DockItem item)
    {
        string? path = item.LaunchPath;
        if (string.IsNullOrWhiteSpace(path)) return;
        if (_config.Pinned.Any(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase))) return;

        _config.Pinned.Add(new PinnedApp { Name = item.Name, Path = path });
        _config.Save();
        _signature = "";
        RefreshApps(force: true);
        _settings?.RefreshPinCount();
    }

    private void RemovePin(PinnedApp pin)
    {
        _config.Pinned.RemoveAll(p =>
            string.Equals(p.Path, pin.Path, StringComparison.OrdinalIgnoreCase) ||
            ReferenceEquals(p, pin));

        _config.Save();
        _signature = "";
        RefreshApps(force: true);
        _settings?.RefreshPinCount();
    }

    private void MovePin(PinnedApp pin, int delta)
    {
        int index = _config.Pinned.FindIndex(p =>
            ReferenceEquals(p, pin) || string.Equals(p.Path, pin.Path, StringComparison.OrdinalIgnoreCase));
        int target = index + delta;
        if (index < 0 || target < 0 || target >= _config.Pinned.Count) return;

        (_config.Pinned[index], _config.Pinned[target]) = (_config.Pinned[target], _config.Pinned[index]);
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

    private void AddPinFromFile(string path, bool hidden = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (_config.Pinned.Any(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase))) return;

        _config.Pinned.Add(new PinnedApp
        {
            Name = Path.GetFileNameWithoutExtension(path),
            Path = path,
            Hidden = hidden
        });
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
        CloseDrawer();
        Native.OpenStartMenu();
    }

    private void Start_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CloseDrawer();
        Native.OpenPowerUserMenu();
    }

    private void Clock_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CloseDrawer();
        Native.OpenNotificationCenter();
    }

    private void Battery_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CloseDrawer();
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
    // Rede, volume e idioma
    // ------------------------------------------------------------------

    private void Wifi_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CloseDrawer();
        Native.OpenQuickSettings();
    }

    private void Volume_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CloseDrawer();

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
        VolumeWaves.Visibility = percent == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        _audio.ToggleMute();
        UpdateSystemIcons(refreshWifi: false);
        VolumeFlyoutValue.Text = _muted ? "Mudo" : _volumePercent + "%";
        MuteButton.Content = _muted ? "Ativar som" : "Silenciar";
    }

    private void Language_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CloseDrawer();
        Native.SendWinKey(Native.VK_SPACE);
    }

    private void Language_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CloseDrawer();

        IntPtr foreground = Native.GetForegroundWindow();
        IntPtr currentHkl = Native.GetForegroundKeyboardLayout();

        var menu = new ContextMenu
        {
            PlacementTarget = LanguageBlock,
            Placement = PlacementMode.Top,
            VerticalOffset = -8
        };

        menu.Items.Add(new MenuItem { Header = "Layout do teclado", IsEnabled = false });

        foreach (KeyboardService.KeyboardInfo layout in KeyboardService.GetLayouts())
        {
            var item = new MenuItem
            {
                Header = Escape(layout.DisplayName),
                IsCheckable = true,
                IsChecked = layout.Hkl == currentHkl
            };

            IntPtr hkl = layout.Hkl;
            item.Click += (_, _) =>
            {
                if (foreground != IntPtr.Zero)
                    Native.PostMessage(foreground, Native.WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl);
            };

            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem
        {
            Header = "Alternar com Win+Espaço",
            IsEnabled = false
        });

        menu.IsOpen = true;
    }

    private void DrawerToggle_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;

        if (DrawerPopup.IsOpen)
        {
            DrawerPopup.IsOpen = false;
            return;
        }

        OpenDrawer();
    }

    private void OpenDrawer()
    {
        AppConfig.Log("Gaveta: abrindo");
        _leftWasDown = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0;
        DrawerPopup.HorizontalOffset = 0;
        DrawerPopup.IsOpen = true;
        CenterDrawer();
        _drawerWatchTimer?.Start();

        Dispatcher.BeginInvoke(() =>
        {
            if (DrawerPopup.IsOpen) CenterDrawer();
        }, DispatcherPriority.Loaded);
    }

    private void CenterDrawer()
    {
        DrawerPanel.UpdateLayout();
        double offset = (DockChrome.ActualWidth - DrawerPanel.ActualWidth) / 2.0;
        DrawerPopup.HorizontalOffset = Math.Max(0, offset);
    }

    private void CloseDrawer()
    {
        if (DrawerPopup.IsOpen)
        {
            AppConfig.Log("Gaveta: fechando");
            DrawerPopup.IsOpen = false;
        }

        _drawerWatchTimer?.Stop();
    }

    private void WatchDrawerClicks()
    {
        bool down = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0;

        if (down && !_leftWasDown)
        {
            // Clique sobre o dock é mantido para permitir arrastar um ícone
            // para dentro da gaveta; clique em qualquer outro lugar fecha.
            if (!IsCursorOver(DockChrome) && !IsCursorOver(DrawerPanel))
                CloseDrawer();
        }

        _leftWasDown = down;
    }

    private static bool IsCursorOver(FrameworkElement element)
    {
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0) return false;
        if (!Native.GetCursorPos(out Native.POINT point)) return false;

        Point origin = element.PointToScreen(new Point(0, 0));
        return new Rect(origin, element.RenderSize).Contains(point.X, point.Y);
    }

    private void Drawer_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DockDragFormat))
            e.Effects = DragDropEffects.Move;
        else if (e.Data.GetDataPresent(DataFormats.FileDrop))
            e.Effects = DragDropEffects.Copy;
        else
            e.Effects = DragDropEffects.None;

        e.Handled = true;
    }

    private void Drawer_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DockDragFormat) is PinDragPayload payload)
        {
            if (payload.Kind is "hide" or "newhide")
                HidePin(payload);

            e.Handled = true;
            return;
        }

        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (string file in files)
            {
                string ext = Path.GetExtension(file);
                if (!ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".exe", StringComparison.OrdinalIgnoreCase))
                    continue;

                AddPinFromFile(file, hidden: true);
            }

            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------
    // Ampliação estilo macOS
    // ------------------------------------------------------------------

    private void DockChrome_MouseMove(object sender, MouseEventArgs e)
    {
        if (_magnifyTimer == null) return;

        Point point = e.GetPosition(AppsRow);

        if (!_pointerInside)
        {
            _pointerSmoothX = point.X;
            _lastMagnifyTicks = Environment.TickCount64;
        }

        _pointerTargetX = point.X;
        _pointerInside = true;

        if (!_magnifyTimer.IsEnabled)
            _magnifyTimer.Start();
    }

    private void DockChrome_MouseLeave(object sender, MouseEventArgs e)
    {
        _pointerInside = false;
    }

    private void UpdateMagnification()
    {
        if (_magnifyTimer == null) return;

        if (_slots.Count == 0 || _slotVelocities.Count != _slots.Count)
        {
            _magnifyTimer.Stop();
            return;
        }

        long now = Environment.TickCount64;
        double dt = _lastMagnifyTicks == 0
            ? 1.0 / 60.0
            : Math.Clamp((now - _lastMagnifyTicks) / 1000.0, 0.001, 0.05);
        _lastMagnifyTicks = now;

        // Suaviza a posição do ponteiro para evitar tremores entre eventos do mouse.
        _pointerSmoothX += (_pointerTargetX - _pointerSmoothX) * (1.0 - Math.Exp(-dt * 26.0));
        double pointer = _pointerSmoothX;

        const double amplitude = 0.30;
        double radius = Math.Max(72.0, _effectiveIconSize * 2.5);
        bool moving = false;
        IconSlot? nearest = null;
        double nearestDistance = double.MaxValue;

        // Integra em passos pequenos para a mola ficar estável.
        int steps = Math.Max(1, (int)Math.Ceiling(dt / 0.008));
        double h = dt / steps;

        for (int i = 0; i < _slots.Count; i++)
        {
            IconSlot slot = _slots[i];
            double target = 1.0;

            if (_pointerInside)
            {
                double distance = Math.Abs(pointer - slot.BaseCenter);
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearest = slot;
                }

                double t = Math.Clamp(1.0 - distance / radius, 0.0, 1.0);
                double falloff = t * t * (3.0 - 2.0 * t);
                target = 1.0 + amplitude * falloff;
            }

            double scale = slot.ScaleTransform.ScaleX;
            double velocity = _slotVelocities[i];

            for (int step = 0; step < steps; step++)
            {
                double accel = (target - scale) * 460.0 - velocity * 33.0;
                velocity += accel * h;
                scale += velocity * h;

                if (scale < 1.0)
                {
                    scale = 1.0;
                    if (velocity < 0) velocity = 0;
                }
                else if (scale > 1.0 + amplitude + 0.02)
                {
                    scale = 1.0 + amplitude + 0.02;
                    velocity = 0;
                }
            }

            if (Math.Abs(scale - target) < 0.0004 && Math.Abs(velocity) < 0.004)
            {
                scale = target;
                velocity = 0;
            }

            if (Math.Abs(slot.ScaleTransform.ScaleX - scale) > 0.0001)
            {
                slot.ScaleTransform.ScaleX = scale;
                slot.ScaleTransform.ScaleY = scale;
            }

            double shift = Math.Sign(slot.BaseCenter - pointer) * (scale - 1.0) * slot.Width * 0.6;
            if (Math.Abs(slot.TranslateTransform.X - shift) > 0.05)
                slot.TranslateTransform.X = shift;

            _slotVelocities[i] = velocity;

            if (Math.Abs(scale - 1.0) > 0.001 || Math.Abs(velocity) > 0.01)
                moving = true;
        }

        // O ícone sob o cursor fica por cima dos vizinhos.
        if (nearest != _raisedSlot)
        {
            if (_raisedSlot != null) Panel.SetZIndex(_raisedSlot, 0);
            if (nearest != null) Panel.SetZIndex(nearest, 10);
            _raisedSlot = nearest;
        }

        if (!moving && !_pointerInside)
            _magnifyTimer.Stop();
    }

    // ------------------------------------------------------------------
    // Menu do dock
    // ------------------------------------------------------------------

    private void DockChrome_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CloseDrawer();

        var menu = new ContextMenu
        {
            PlacementTarget = DockChrome,
            Placement = PlacementMode.Top,
            VerticalOffset = -6
        };

        var settings = new MenuItem { Header = "Configurações do Dock…" };
        settings.Click += (_, _) => OpenSettings();
        menu.Items.Add(settings);

        var import = new MenuItem { Header = "Importar fixados da barra de tarefas" };
        import.Click += (_, _) => ImportTaskbarPins();
        menu.Items.Add(import);

        if (_hiddenCount > 0)
        {
            var showAll = new MenuItem { Header = "Mostrar todos os ícones ocultos" };
            showAll.Click += (_, _) => ShowAllHidden();
            menu.Items.Add(showAll);
        }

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

        menu.IsOpen = true;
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
        if (e.Data.GetDataPresent(DockDragFormat))
            e.Effects = DragDropEffects.Move;
        else if (e.Data.GetDataPresent(DataFormats.FileDrop))
            e.Effects = DragDropEffects.Copy;
        else
            e.Effects = DragDropEffects.None;

        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DockDragFormat) is PinDragPayload payload)
        {
            if (payload.Kind == "show" && !string.IsNullOrWhiteSpace(payload.Path))
            {
                PinnedApp? pin = _config.Pinned.FirstOrDefault(p =>
                    string.Equals(p.Path, payload.Path, StringComparison.OrdinalIgnoreCase));

                if (pin != null) ShowPin(pin);
                CloseDrawer();
            }

            e.Handled = true;
            return;
        }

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

