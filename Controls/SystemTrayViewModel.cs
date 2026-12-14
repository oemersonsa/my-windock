using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Dock.Services;

namespace Dock.Controls;

/// <summary>
/// Estado visual da área de sistema (Wi-Fi, volume, bateria e relógio).
/// O <see cref="SystemTray"/> apenas exibe estas propriedades; toda
/// a escolha de glifo/cor por estado fica aqui. Os glifos vêm do dicionário
/// único <c>Themes/Glyphs.xaml</c> e as cores dos brushes de tema em
/// <c>Themes/Controls.xaml</c>.
/// </summary>
public sealed class SystemTrayViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private static readonly Brush IconBrushFallback = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF));
    private static readonly Brush MutedBrushFallback = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF));
    private static readonly Brush WarningBrushFallback = new SolidColorBrush(Color.FromRgb(0xFF, 0xC2, 0x4B));
    private static readonly Brush CriticalBrushFallback = new SolidColorBrush(Color.FromRgb(0xFF, 0x5F, 0x5F));
    private static readonly Brush ChargingBrushFallback = new SolidColorBrush(Color.FromRgb(0x7E, 0xD4, 0x91));

    private string _wifiGlyph = "";
    private Brush _wifiBrush = IconBrushFallback;
    private string _wifiToolTip = "";
    private bool _wifiVisible;

    private string _volumeGlyph = "";
    private Brush _volumeBrush = IconBrushFallback;
    private string _volumeToolTip = "";
    private bool _volumeVisible;

    private string _batteryGlyph = "";
    private Brush _batteryBrush = IconBrushFallback;
    private string _batteryToolTip = "";
    private bool _batteryVisible;

    private string _clockText = "";
    private string _dateText = "";
    private string _clockToolTip = "";

    public string WifiGlyph { get => _wifiGlyph; private set => SetField(ref _wifiGlyph, value); }
    public Brush WifiBrush { get => _wifiBrush; private set => SetField(ref _wifiBrush, value); }
    public string WifiToolTip { get => _wifiToolTip; private set => SetField(ref _wifiToolTip, value); }
    public bool WifiVisible { get => _wifiVisible; private set => SetField(ref _wifiVisible, value); }

    public string VolumeGlyph { get => _volumeGlyph; private set => SetField(ref _volumeGlyph, value); }
    public Brush VolumeBrush { get => _volumeBrush; private set => SetField(ref _volumeBrush, value); }
    public string VolumeToolTip { get => _volumeToolTip; private set => SetField(ref _volumeToolTip, value); }
    public bool VolumeVisible { get => _volumeVisible; private set => SetField(ref _volumeVisible, value); }

    public string BatteryGlyph { get => _batteryGlyph; private set => SetField(ref _batteryGlyph, value); }
    public Brush BatteryBrush { get => _batteryBrush; private set => SetField(ref _batteryBrush, value); }
    public string BatteryToolTip { get => _batteryToolTip; private set => SetField(ref _batteryToolTip, value); }
    public bool BatteryVisible { get => _batteryVisible; private set => SetField(ref _batteryVisible, value); }

    public string ClockText { get => _clockText; private set => SetField(ref _clockText, value); }
    public string DateText { get => _dateText; private set => SetField(ref _dateText, value); }
    public string ClockToolTip { get => _clockToolTip; private set => SetField(ref _clockToolTip, value); }

    // -----------------------------------------------------------------
    // Wi-Fi / Ethernet
    // -----------------------------------------------------------------

    public void SetWifi(WlanService.WifiState state)
    {
        if (state.IsEthernet)
        {
            WifiVisible = true;
            WifiGlyph = Glyph("Glyph.Ethernet", '\uE909');
            WifiBrush = state.HasInternet ? IconBrush : WarningBrush;
            WifiToolTip = state.HasInternet
                ? "Ethernet: conectado — clique para gerenciar as redes"
                : "Ethernet: conectado, sem internet — clique para gerenciar as redes";
            return;
        }

        if (!state.HasWifi)
        {
            WifiVisible = false;
            return;
        }

        WifiVisible = true;

        if (!state.Connected)
        {
            WifiGlyph = Glyph("Glyph.WifiOff", '\uE871');
            WifiBrush = IconBrush;
            WifiToolTip = "Wi-Fi: não conectado — clique para abrir as redes";
            return;
        }

        WifiGlyph = state.SignalPercent switch
        {
            >= 70 => Glyph("Glyph.Wifi4", '\uE701'),
            >= 40 => Glyph("Glyph.Wifi3", '\uE874'),
            >= 15 => Glyph("Glyph.Wifi2", '\uE873'),
            _ => Glyph("Glyph.Wifi1", '\uE872')
        };
        WifiBrush = state.HasInternet ? IconBrush : WarningBrush;

        if (string.IsNullOrWhiteSpace(state.Ssid))
        {
            WifiToolTip = state.HasInternet
                ? "Wi-Fi: conectado — clique para abrir as redes"
                : "Wi-Fi: conectado, sem internet — clique para abrir as redes";
            return;
        }

        if (!state.HasInternet)
        {
            WifiToolTip = $"Wi-Fi: {state.Ssid}, sem internet — clique para abrir as redes";
            return;
        }

        string strength = state.SignalPercent switch
        {
            >= 66 => ", sinal forte",
            >= 33 => ", sinal médio",
            > 0 => ", sinal fraco",
            _ => ""
        };
        WifiToolTip = $"Wi-Fi: {state.Ssid}{strength} — clique para abrir as redes";
    }

    // -----------------------------------------------------------------
    // Volume
    // -----------------------------------------------------------------

    public void SetVolume(int percent, bool muted, bool available)
    {
        VolumeVisible = available;
        if (!available) return;

        // A propriedade só muda (e o TextBlock só redesenha) quando o glifo
        // realmente muda — trocar de faixa não pisca o ícone.
        VolumeGlyph = muted || percent == 0 ? Glyph("Glyph.VolumeMute", '\uE74F')
            : percent <= 33 ? Glyph("Glyph.VolumeLow", '\uE993')
            : percent <= 66 ? Glyph("Glyph.VolumeMedium", '\uE994')
            : Glyph("Glyph.VolumeHigh", '\uE995');
        VolumeBrush = IconBrush;
        VolumeToolTip = muted ? $"Volume: mudo ({percent}%)" : $"Volume: {percent}%";
    }

    // -----------------------------------------------------------------
    // Bateria
    // -----------------------------------------------------------------

    public void SetBattery(Native.BatteryInfo battery)
    {
        if (!battery.Available)
        {
            BatteryVisible = false;
            return;
        }

        BatteryVisible = true;

        if (battery.Unknown)
        {
            BatteryGlyph = Glyph("Glyph.Battery0", '\uE850');
            BatteryBrush = MutedBrush;
            BatteryToolTip = "Bateria: estado desconhecido";
            return;
        }

        int level10 = Math.Clamp((int)Math.Round(battery.Percent / 10.0), 0, 9);
        int level9 = Math.Clamp(level10, 0, 8);

        BatteryGlyph = battery.Charging
            ? Glyph("Glyph.BatteryCharging" + level9, (char)(0xE85A + level9))
            : battery.IsSaver
                ? Glyph("Glyph.BatterySaver" + level9, (char)(0xE863 + level9))
                : Glyph("Glyph.Battery" + level10, (char)(0xE850 + level10));

        BatteryBrush = battery.Percent < 10 ? CriticalBrush
            : battery.Percent < 20 ? WarningBrush
            : battery.Charging ? ChargingBrush
            : IconBrush;

        BatteryToolTip = battery.Charging
            ? $"Bateria: {battery.Percent}% (carregando)"
            : battery.Full
                ? $"Bateria: {battery.Percent}% (cheia, na tomada)"
                : battery.IsSaver
                    ? $"Bateria: {battery.Percent}% (economia de energia)"
                    : battery.OnAc
                        ? $"Bateria: {battery.Percent}% (na tomada)"
                        : battery.Percent <= 20
                            ? $"Bateria: {battery.Percent}% (descarregando, nível baixo)"
                            : $"Bateria: {battery.Percent}% (descarregando)";
    }

    // -----------------------------------------------------------------
    // Relógio
    // -----------------------------------------------------------------

    public void SetClock(DateTime now)
    {
        ClockText = now.ToString("HH:mm", CultureInfo.CurrentCulture);
        DateText = now.ToString("ddd, dd/MM", CultureInfo.CurrentCulture)
            .Replace(".", string.Empty);
        ClockToolTip = now.ToString("dddd, d 'de' MMMM 'de' yyyy", CultureInfo.CurrentCulture);
    }

    // -----------------------------------------------------------------
    // Recursos (glifos e brushes de tema)
    // -----------------------------------------------------------------

    private static Brush IconBrush => ResourceBrush("SysIconBrush", IconBrushFallback);
    private static Brush MutedBrush => ResourceBrush("SysMutedBrush", MutedBrushFallback);
    private static Brush WarningBrush => ResourceBrush("SysWarningBrush", WarningBrushFallback);
    private static Brush CriticalBrush => ResourceBrush("SysCriticalBrush", CriticalBrushFallback);
    private static Brush ChargingBrush => ResourceBrush("SysChargingBrush", ChargingBrushFallback);

    private static Brush ResourceBrush(string key, Brush fallback) =>
        Application.Current?.TryFindResource(key) as Brush ?? fallback;

    private static string Glyph(string key, char fallback) =>
        Application.Current?.TryFindResource(key) as string ?? fallback.ToString();

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }
}

/// <summary>bool → Visibility para os indicadores da área de sistema.</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Visibility.Visible;
}
