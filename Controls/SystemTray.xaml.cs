using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Dock.Controls;

/// <summary>
/// Área de sistema do dock: pílula com Wi-Fi/volume/bateria e relógio.
/// Apenas apresenta o <see cref="SystemTrayViewModel"/> e
/// repassa cliques; nenhuma lógica de estado vive aqui.
/// </summary>
public partial class SystemTray : System.Windows.Controls.UserControl
{
    private SystemTrayViewModel? _viewModel;

    public SystemTray()
    {
        InitializeComponent();
    }

    /// <summary>ViewModel exibido pelo controle (define o DataContext).</summary>
    public SystemTrayViewModel? ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            DataContext = value;
        }
    }

    // Destino do popup de volume definido pelo hospedeiro (MainWindow).
    public FrameworkElement VolumeHitElement => VolumeHitArea;

    public event EventHandler<MouseButtonEventArgs>? WifiClicked;
    public event EventHandler<MouseButtonEventArgs>? VolumeClicked;
    public event EventHandler<MouseButtonEventArgs>? BatteryClicked;
    public event EventHandler<MouseButtonEventArgs>? ClockClicked;

    /// <summary>Clique no fundo da pílula (fora dos glifos): configurações rápidas.</summary>
    public event EventHandler<MouseButtonEventArgs>? PillClicked;

    // -----------------------------------------------------------------
    // Pílula: hover/pressed com transição suave sobre a camada de fundo
    // -----------------------------------------------------------------

    private Brush HoverBrush =>
        TryFindResource("SysPillHoverBrush") as Brush ??
        new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));

    private Brush PressedBrush =>
        TryFindResource("SysPillPressedBrush") as Brush ??
        new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));

    private void AnimatePill(double opacity, Brush? brush = null)
    {
        if (brush != null) PillOverlay.Background = brush;

        var animation = new DoubleAnimation(opacity, TimeSpan.FromMilliseconds(130))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        PillOverlay.BeginAnimation(OpacityProperty, animation);
    }

    private void Pill_MouseEnter(object sender, MouseEventArgs e) => AnimatePill(1, HoverBrush);

    private void Pill_MouseLeave(object sender, MouseEventArgs e) => AnimatePill(0);

    private void Pill_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        AnimatePill(1, PressedBrush);

    private void Pill_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        AnimatePill(1, HoverBrush);
        PillClicked?.Invoke(this, e);
    }

    // -----------------------------------------------------------------
    // Áreas clicáveis dos glifos: tratam o clique (sem borbulhar para a
    // pílula), restauram o fundo de hover e repassam ao hospedeiro.
    // -----------------------------------------------------------------

    private void WifiHit_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        AnimatePill(1, HoverBrush);
        WifiClicked?.Invoke(this, e);
    }

    private void VolumeHit_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        AnimatePill(1, HoverBrush);
        VolumeClicked?.Invoke(this, e);
    }

    private void BatteryHit_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        AnimatePill(1, HoverBrush);
        BatteryClicked?.Invoke(this, e);
    }

    private void ClockHit_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ClockClicked?.Invoke(this, e);
    }
}
