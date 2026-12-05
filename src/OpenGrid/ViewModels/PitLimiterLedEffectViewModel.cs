using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenGrid.Models;

namespace OpenGrid.ViewModels;

/// <summary>
/// Static LED frame shown while the pit/speed limiter is active.
/// </summary>
public sealed partial class PitLimiterLedEffectViewModel : LedEffectViewModel, INotifyDataErrorInfo
{
    private readonly Dictionary<string, string> _errors = [];
    private int _ledCount;
    private int _flickerMs;

    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    public bool HasErrors => _errors.Count > 0;

    public IEnumerable GetErrors(string? propertyName) =>
        propertyName is not null && _errors.TryGetValue(propertyName, out var error)
            ? new[] { error }
            : Array.Empty<string>();

    public ObservableCollection<RpmLedCellViewModel> Leds { get; } = [];

    [ObservableProperty]
    private bool _flicker;

    [ObservableProperty]
    private string _flickerTimeText;

    public int FlickerMs => _flickerMs;

    public PitLimiterLedEffectViewModel(
        LedEffectSettings settings,
        int ledCount,
        Action onChanged,
        Action<LedEffectViewModel> onRemove)
        : base(settings, onChanged, onRemove)
    {
        _ledCount = Math.Max(1, ledCount);
        _flicker = settings.StaticFlicker;
        _flickerMs = Math.Clamp(settings.StaticFlickerMs, RpmLedSegment.MinFlickerMs, RpmLedSegment.MaxFlickerMs);
        _flickerTimeText = _flickerMs.ToString();

        var source = NormalizeStaticLeds(settings.StaticLeds ?? [], _ledCount);
        for (var i = 0; i < _ledCount; i++)
        {
            Leds.Add(new RpmLedCellViewModel(i + 1, source[i], Save));
        }

        Save();
        CompleteInitialization();
    }

    private static List<Avalonia.Media.Color> NormalizeStaticLeds(IReadOnlyList<Avalonia.Media.Color> source, int target)
    {
        target = Math.Max(1, target);
        if (source.Count == 0)
        {
            return Enumerable.Repeat(LedColorPalette.Red, target).ToList();
        }

        // Preserve exact layout; don't invent colors for missing slots.
        return Enumerable.Range(0, target)
            .Select(i => i < source.Count ? source[i] : RpmLedSegment.OffLed)
            .ToList();
    }

    public override void Resize(int ledCount)
    {
        _ledCount = Math.Max(1, ledCount);

        while (Leds.Count < _ledCount)
        {
            Leds.Add(new RpmLedCellViewModel(Leds.Count + 1, RpmLedSegment.OffLed, Save));
        }

        while (Leds.Count > _ledCount)
        {
            Leds.RemoveAt(Leds.Count - 1);
        }

        Settings.StaticLeds = Leds.Select(static x => x.Color).ToList();
    }

    [RelayCommand]
    private void FillRed()
    {
        SetAll(LedColorPalette.Red);
    }

    [RelayCommand]
    private void ClearAll()
    {
        SetAll(RpmLedSegment.OffLed);
    }

    private void SetAll(Avalonia.Media.Color color)
    {
        foreach (var led in Leds)
        {
            led.Color = color;
        }

        Save();
    }

    partial void OnFlickerChanged(bool value) => Save();

    partial void OnFlickerTimeTextChanged(string value)
    {
        if (int.TryParse(value, out var milliseconds) &&
            milliseconds is >= RpmLedSegment.MinFlickerMs and <= RpmLedSegment.MaxFlickerMs)
        {
            _flickerMs = milliseconds;
            SetError(nameof(FlickerTimeText), null);
        }
        else
        {
            SetError(
                nameof(FlickerTimeText),
                $"Enter a whole number between {RpmLedSegment.MinFlickerMs} and {RpmLedSegment.MaxFlickerMs} ms");
        }

        Save();
    }

    private void Save()
    {
        Settings.StaticLeds = Leds.Select(static x => x.Color).ToList();
        Settings.StaticFlicker = Flicker;
        Settings.StaticFlickerMs = FlickerMs;
        NotifyChanged();
    }

    private void SetError(string propertyName, string? error)
    {
        if (error is null)
        {
            if (_errors.Remove(propertyName))
            {
                ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
            }

            return;
        }

        if (_errors.TryGetValue(propertyName, out var current) && current == error)
        {
            return;
        }

        _errors[propertyName] = error;
        ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
    }
}
