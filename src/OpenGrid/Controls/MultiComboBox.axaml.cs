using System;
using System.Collections;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace OpenGrid.Controls;

public partial class MultiComboBox : UserControl
{
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<MultiComboBox, IEnumerable?>(nameof(ItemsSource));

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<MultiComboBox, string?>(nameof(Text));

    public static readonly StyledProperty<ICommand?> ClearCommandProperty =
        AvaloniaProperty.Register<MultiComboBox, ICommand?>(nameof(ClearCommand));

    public static readonly StyledProperty<string> ClearButtonTextProperty =
        AvaloniaProperty.Register<MultiComboBox, string>(nameof(ClearButtonText), "Clear selection");

    public static readonly StyledProperty<double> MaxDropDownHeightProperty =
        AvaloniaProperty.Register<MultiComboBox, double>(nameof(MaxDropDownHeight), 280d);

    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public ICommand? ClearCommand
    {
        get => GetValue(ClearCommandProperty);
        set => SetValue(ClearCommandProperty, value);
    }

    public string ClearButtonText
    {
        get => GetValue(ClearButtonTextProperty);
        set => SetValue(ClearButtonTextProperty, value);
    }

    public double MaxDropDownHeight
    {
        get => GetValue(MaxDropDownHeightProperty);
        set => SetValue(MaxDropDownHeightProperty, value);
    }

    public MultiComboBox()
    {
        InitializeComponent();
    }

    private void OnFlyoutOpened(object? sender, EventArgs e)
    {
        if (sender is not Flyout { Target: Control target, Content: Control content })
        {
            return;
        }

        var width = target.Bounds.Width;
        if (width <= 0)
        {
            return;
        }

        var presenter = content.FindAncestorOfType<FlyoutPresenter>();
        if (presenter is not null)
        {
            presenter.MinWidth = width;
            presenter.MaxWidth = width;
            return;
        }

        content.MinWidth = width;
    }
}
