using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using OpenGrid.Models;

namespace OpenGrid.ViewModels;

public sealed partial class RpmLedEffectViewModel : LedEffectViewModel
{
    private readonly RpmSegmentedLedEffect _effect;
    private int _ledCount;

    public ObservableCollection<RpmLedSegmentViewModel> Segments { get; } = [];

    public RpmLedEffectViewModel(
        RpmSegmentedLedEffect effect,
        int ledCount,
        Action onChanged,
        Action<LedEffectViewModel> onRemove)
        : base(effect, onChanged, onRemove)
    {
        _effect = effect;
        _ledCount = ledCount;

        foreach (var segment in RpmLedSegment.Normalize(effect.Segments, ledCount))
        {
            Segments.Add(new RpmLedSegmentViewModel(segment, ledCount, SaveSegments, RemoveSegment, DuplicateSegment));
        }

        ReindexSegments();
        SaveSegments();
        CompleteInitialization();
    }

    public override void Resize(int ledCount)
    {
        _ledCount = ledCount;
        foreach (var segment in Segments)
        {
            segment.Resize(ledCount);
        }

        _effect.Segments = Segments.Select(static segment => segment.ToModel()).ToList();
    }

    [RelayCommand]
    private void AddSegment()
    {
        Segments.Add(new RpmLedSegmentViewModel(
            new RpmLedSegment(Enumerable.Repeat(RpmLedSegment.OffLed, _ledCount), 100),
            _ledCount,
            SaveSegments,
            RemoveSegment,
            DuplicateSegment));

        ReindexSegments();
        SaveSegments();
    }

    private void DuplicateSegment(RpmLedSegmentViewModel segment)
    {
        var index = Segments.IndexOf(segment);
        if (index < 0) return;

        Segments.Insert(index + 1, new RpmLedSegmentViewModel(segment.ToModel(), _ledCount, SaveSegments, RemoveSegment, DuplicateSegment));
        ReindexSegments();
        SaveSegments();
    }

    private void RemoveSegment(RpmLedSegmentViewModel segment)
    {
        if (Segments.Count <= 1 || !Segments.Remove(segment)) return;
        ReindexSegments();
        SaveSegments();
    }

    private void SaveSegments()
    {
        _effect.Segments = Segments.Select(static segment => segment.ToModel()).ToList();
        NotifyChanged();
    }

    private void ReindexSegments()
    {
        for (var i = 0; i < Segments.Count; i++)
        {
            Segments[i].Index = i + 1;
        }
    }
}
