using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Dock.Models;

namespace Dock.Controls;

/// <summary>Um ícone do dock, com indicador de execução e transformação para a ampliação.</summary>
public sealed class IconSlot : Grid
{
    public event EventHandler? Clicked;
    public event EventHandler? RightClicked;
    public event EventHandler? MiddleClicked;

    private readonly Grid _iconLayer;
    private readonly Image _image;
    private readonly Grid _fallback;
    private readonly Border _dot;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _bounce = new(0, 0);
    private readonly TranslateTransform _translate = new(0, 0);

    public DockItem? Item { get; set; }
    public double BaseCenter { get; set; }

    /// <summary>Escala aplicada somente ao ícone (o indicador de execução não escala).</summary>
    public ScaleTransform ScaleTransform => _scale;

    /// <summary>Deslocamento horizontal do conjunto ícone + indicador.</summary>
    public TranslateTransform TranslateTransform => _translate;

    public IconSlot(string label, double slotWidth, double slotHeight, double iconSize)
    {
        Width = slotWidth;
        Height = slotHeight;
        Background = Brushes.Transparent;
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
        RenderTransform = _translate;

        _iconLayer = new Grid
        {
            Width = iconSize,
            Height = iconSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            // Centrado no slot: alinhado ao centro da barra junto com os
            // demais elementos (o indicador fica na margem inferior do slot).
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 1)
        };
        _iconLayer.RenderTransform = new TransformGroup { Children = { _scale, _bounce } };
        Children.Add(_iconLayer);

        ToolTip = label;
        ToolTipService.SetInitialShowDelay(this, 380);
        ToolTipService.SetShowDuration(this, 4000);
        ToolTipService.SetPlacement(this, PlacementMode.Top);
        ToolTipService.SetVerticalOffset(this, -6);
        ToolTipService.SetHorizontalOffset(this, 0);

        _fallback = new Grid
        {
            Width = iconSize,
            Height = iconSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        _fallback.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(iconSize * 0.24),
            Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
            BorderThickness = new Thickness(1)
        });
        _fallback.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(label) ? "?" : label[..1].ToUpperInvariant(),
            FontSize = Math.Max(10, iconSize * 0.4),
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        _iconLayer.Children.Add(_fallback);

        _image = new Image
        {
            Width = iconSize,
            Height = iconSize,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true,
            Visibility = Visibility.Collapsed
        };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        RenderOptions.SetEdgeMode(_image, EdgeMode.Unspecified);
        _iconLayer.Children.Add(_image);

        _dot = new Border
        {
            Width = 4,
            Height = 4,
            CornerRadius = new CornerRadius(2),
            Background = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 1),
            Opacity = 0,
            IsHitTestVisible = false
        };
        Children.Add(_dot);

        MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Bounce();
            Clicked?.Invoke(this, EventArgs.Empty);
        };
        MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            RightClicked?.Invoke(this, EventArgs.Empty);
        };
        MouseUp += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            e.Handled = true;
            MiddleClicked?.Invoke(this, EventArgs.Empty);
        };
    }

    public void SetIcon(ImageSource? icon)
    {
        if (icon == null)
        {
            _image.Source = null;
            _image.Visibility = Visibility.Collapsed;
            _fallback.Visibility = Visibility.Visible;
            return;
        }

        _image.Source = icon;
        _image.Visibility = Visibility.Visible;
        _fallback.Visibility = Visibility.Collapsed;
    }

    public void SetLabel(string label)
    {
        ToolTip = label;
    }

    public void SetState(bool running, bool active)
    {
        _dot.Opacity = running ? 1 : 0;
        _dot.Width = active ? 7 : 4;
        _dot.Background = active ? Brushes.White : new SolidColorBrush(Color.FromArgb(190, 255, 255, 255));
    }

    /// <summary>Pequeno salto ao clicar, sem interferir na mola de magnificação.</summary>
    private void Bounce()
    {
        _bounce.BeginAnimation(TranslateTransform.YProperty, null);
        var animation = new DoubleAnimation(0, -5, TimeSpan.FromMilliseconds(75))
        {
            AutoReverse = true,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        _bounce.BeginAnimation(TranslateTransform.YProperty, animation);
    }
}
