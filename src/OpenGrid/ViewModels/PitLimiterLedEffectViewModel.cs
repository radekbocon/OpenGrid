using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenGrid.Models;

namespace OpenGrid.ViewModels;

public sealed partial class PitLimiterLedEffectViewModel : LedEffectViewModel, INotifyDataErrorInfo
{
    private readonly PitLimiterLedEffect _effect;
    private readonly Dictionary<string, string> _errors = [];
    private int _ledCount;
    private int _flickerMs;

    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;
    public bool HasErrors => _errors.Count > 0;
    public IEnumerable GetErrors(string? propertyName) =>
        propertyName is not null && _errors.TryGetValue(propertyName, out var error) ? new[] { error } : Array.Empty<string>();

    public ObservableCollection<RpmLedCellViewModel> Leds { get; } = [];

    [ObservableProperty] private bool _flicker;
    [ObservableProperty] private string _flickerTimeText;
    public int FlickerMs => _flickerMs;

    public PitLimiterLedEffectViewModel(PitLimiterLedEffect effect, int ledCount, Action onChanged, Action<LedEffectViewModel> onRemove)
        : base(effect, onChanged, onRemove)
    {
        _effect = effect;
        _ledCount = Math.Max(1, ledCount);
        _flicker = effect.StaticFlicker;
        _flickerMs = Math.Clamp(effect.StaticFlickerMs, RpmLedSegment.MinFlickerMs, RpmLedSegment.MaxFlickerMs);
        _flickerTimeText = _flickerMs.ToString();

        var source = PitLimiterLedEffect.NormalizeStaticLeds(effect.StaticLeds, _ledCount);
        for (var i = 0; i < _ledCount; i++)
        {
            Leds.Add(new RpmLedCellViewModel(i + 1, source[i], Save));
        }

        Save();
        CompleteInitialization();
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
        _effect.StaticLeds = Leds.Select(static x => x.Color).ToList();
    }

    [RelayCommand] private void FillRed() => SetAll(LedColorPalette.Red);
    [RelayCommand] private void ClearAll() => SetAll(RpmLedSegment.OffLed);

    private void SetAll(Avalonia.Media.Color color)
    {
        foreach (var led in Leds) led.Color = color;
        Save();
    }

    partial void OnFlickerChanged(bool value) => Save();

    partial void OnFlickerTimeTextChanged(string value)
    {
        if (int.TryParse(value, out var milliseconds) && milliseconds is >= RpmLedSegment.MinFlickerMs and <= RpmLedSegment.MaxFlickerMs)
        {
            _flickerMs = milliseconds;
            SetError(nameof(FlickerTimeText), null);
        }
        else
        {
            SetError(nameof(FlickerTimeText), $"Enter a whole number between {RpmLedSegment.MinFlickerMs} and {RpmLedSegment.MaxFlickerMs} ms");
        }
        Save();
    }

    private void Save()
    {
        _effect.StaticLeds = Leds.Select(static x => x.Color).ToList();
        _effect.StaticFlicker = Flicker;
        _effect.StaticFlickerMs = FlickerMs;
        NotifyChanged();
    }

    private void SetError(string propertyName, string? error)
    {
        if (error is null)
        {
            if (_errors.Remove(propertyName)) ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
            return;
        }
        if (_errors.TryGetValue(propertyName, out var current) && current == error) return;
        _errors[propertyName] = error;
        ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
    }
}
