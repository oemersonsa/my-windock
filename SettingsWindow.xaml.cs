using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Dock.Services;

namespace Dock;

public partial class SettingsWindow : Window
{
    private readonly AppConfig _config;
    private readonly MainWindow _dock;
    private readonly DispatcherTimer _applyTimer;
    private bool _loading;

    public SettingsWindow(AppConfig config, MainWindow dock)
    {
        InitializeComponent();
        _config = config;
        _dock = dock;

        _applyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _applyTimer.Tick += (_, _) =>
        {
            _applyTimer.Stop();
            _config.Save();
            _dock.ApplyConfig();
        };

        LoadValues();

        OpacitySlider.ValueChanged += Opacity_ValueChanged;
        HeightSlider.ValueChanged += Height_ValueChanged;
        IconSlider.ValueChanged += Icon_ValueChanged;
        HideTaskbarCheck.Click += HideTaskbar_Click;
        AutoHideCheck.Click += AutoHide_Click;
        DodgeCheck.Click += Dodge_Click;
        StartupCheck.Click += Startup_Click;
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        Native.ApplyDarkTitleBar(new WindowInteropHelper(this).Handle);
    }

    private void LoadValues()
    {
        _loading = true;

        OpacitySlider.Value = Math.Round(_config.BackgroundOpacity * 100);
        HeightSlider.Value = Math.Clamp(_config.Height, HeightSlider.Minimum, HeightSlider.Maximum);

        IconSlider.Maximum = Math.Max(24, Math.Min(56, Math.Round(HeightSlider.Value) - 6));
        IconSlider.Value = Math.Clamp(_config.IconSize, IconSlider.Minimum, IconSlider.Maximum);

        HideTaskbarCheck.IsChecked = _config.HideWindowsTaskbar;
        AutoHideCheck.IsChecked = _config.AutoHideFullscreen;
        DodgeCheck.IsChecked = _config.DodgeWindows;
        StartupCheck.IsChecked = StartupManager.IsEnabled();

        _loading = false;
        UpdateLabels();
        RefreshPinCount();
    }

    public void SyncFromConfig()
    {
        _loading = true;

        OpacitySlider.Value = Math.Round(_config.BackgroundOpacity * 100);
        HeightSlider.Value = Math.Clamp(_config.Height, HeightSlider.Minimum, HeightSlider.Maximum);
        IconSlider.Maximum = Math.Max(24, Math.Min(56, Math.Round(HeightSlider.Value) - 6));
        IconSlider.Value = Math.Clamp(_config.IconSize, IconSlider.Minimum, IconSlider.Maximum);
        HideTaskbarCheck.IsChecked = _config.HideWindowsTaskbar;
        AutoHideCheck.IsChecked = _config.AutoHideFullscreen;
        DodgeCheck.IsChecked = _config.DodgeWindows;
        StartupCheck.IsChecked = StartupManager.IsEnabled();

        _loading = false;
        UpdateLabels();
        RefreshPinCount();
    }

    public void RefreshPinCount()
    {
        int hidden = _config.Pinned.Count(p => p.Hidden);
        int total = _dock.PinnedCount;

        string text = total == 1 ? "1 aplicativo fixado" : $"{total} aplicativos fixados";
        if (hidden > 0)
            text += hidden == 1 ? " (1 na gaveta)" : $" ({hidden} na gaveta)";

        PinsInfo.Text = text;
    }

    private void UpdateLabels()
    {
        OpacityValue.Text = $"{Math.Round(OpacitySlider.Value)}%";
        HeightValue.Text = $"{Math.Round(HeightSlider.Value)} px";
        IconValue.Text = $"{Math.Round(IconSlider.Value)} px";
    }

    private void ScheduleApply()
    {
        _applyTimer.Stop();
        _applyTimer.Start();
    }

    private void Opacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;

        _config.BackgroundOpacity = Math.Round(e.NewValue) / 100.0;
        UpdateLabels();
        ScheduleApply();
    }

    private void Height_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;

        _config.Height = Math.Round(e.NewValue);

        _loading = true;
        IconSlider.Maximum = Math.Max(24, Math.Min(56, Math.Round(e.NewValue) - 6));
        _loading = false;

        _config.IconSize = Math.Round(IconSlider.Value);
        UpdateLabels();
        ScheduleApply();
    }

    private void Icon_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;

        _config.IconSize = Math.Round(e.NewValue);
        UpdateLabels();
        ScheduleApply();
    }

    private void HideTaskbar_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        _config.HideWindowsTaskbar = HideTaskbarCheck.IsChecked == true;
        _config.Save();
        _dock.ApplyConfig();
    }

    private void AutoHide_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        _config.AutoHideFullscreen = AutoHideCheck.IsChecked == true;
        _config.Save();
        _dock.ApplyConfig();
    }

    private void Dodge_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        _config.DodgeWindows = DodgeCheck.IsChecked == true;
        _config.Save();
        _dock.ApplyConfig();
    }

    private void Startup_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        bool enabled = StartupCheck.IsChecked == true;
        StartupManager.SetEnabled(enabled);
        _config.RunAtStartup = enabled;
        _config.Save();
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        _dock.ImportTaskbarPins();
        RefreshPinCount();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _loading = true;

        OpacitySlider.Value = 58;
        HeightSlider.Value = 56;
        IconSlider.Maximum = 50;
        IconSlider.Value = 42;
        HideTaskbarCheck.IsChecked = true;
        AutoHideCheck.IsChecked = true;
        DodgeCheck.IsChecked = true;

        _loading = false;

        _config.BackgroundOpacity = 0.58;
        _config.Height = 56;
        _config.IconSize = 42;
        _config.HideWindowsTaskbar = true;
        _config.AutoHideFullscreen = true;
        _config.DodgeWindows = true;
        _config.Magnification = new MagnificationOptions();

        UpdateLabels();
        _config.Save();
        _dock.ApplyConfig();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _applyTimer.Stop();
        _config.Save();
        _dock.ApplyConfig();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }
}
