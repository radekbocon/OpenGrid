using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenGrid.Models;
using OpenGrid.ViewModels;

namespace OpenGrid.Controls;

public partial class LedControl : UserControl
{
    public static readonly StyledProperty<IEnumerable<RpmLedCellViewModel>?> LedsProperty =
        AvaloniaProperty.Register<LedControl, IEnumerable<RpmLedCellViewModel>?>(nameof(Leds));

    public static readonly StyledProperty<Color> FillColorProperty =
        AvaloniaProperty.Register<LedControl, Color>(nameof(FillColor), LedColorPalette.Red);

    public IEnumerable<RpmLedCellViewModel>? Leds
    {
        get => GetValue(LedsProperty);
        set => SetValue(LedsProperty, value);
    }

    public Color FillColor
    {
        get => GetValue(FillColorProperty);
        set => SetValue(FillColorProperty, value);
    }

    public LedControl()
    {
        InitializeComponent();
    }

    private void OnFillColorClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (Leds is null)
        {
            return;
        }

        foreach (var led in Leds)
        {
            led.Color = FillColor;
        }
    }
}
