using System.Runtime.InteropServices;
using OpenGrid.Services.Devices;
using SDL3;

namespace OpenGrid.Services.Sound;

internal static class BassShakerChannelTester
{
    private const int DefaultSampleRate = 48000;
    private const int DefaultPulseDurationMs = 220;
    private const int FadeDurationMs = 20;
    private const double DefaultPulseFrequency = 45;
    private const double DefaultTestVolume = 0.35;
    private const double PulseAmplitude = 1.0;

    public static async Task TestChannelsAsync(
        string deviceId,
        IReadOnlyCollection<int?> channelIndexes,
        double? frequency = null,
        double? durationMs = null,
        double? volume = null)
    {
        SdlAudio.EnsureInitialized();
        var deviceInstance = BassShakerOutput.ResolveDeviceInstance(deviceId);
        if (!SDL.GetAudioDeviceFormat(deviceInstance, out var deviceSpec, out _))
        {
            throw new InvalidOperationException(
                $"Failed to query audio device format for '{deviceId}': {SDL.GetError()}");
        }

        var channelCount = Math.Max(deviceSpec.Channels, 1);
        var testAllChannels = channelIndexes.Contains(null);
        var selectedChannels = channelIndexes
            .Where(static channelIndex => channelIndex.HasValue)
            .Select(static channelIndex => channelIndex!.Value)
            .Where(channelIndex => (uint)channelIndex < (uint)channelCount)
            .ToHashSet();
        if (!testAllChannels && selectedChannels.Count == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(channelIndexes));
        }

        var sampleRate = deviceSpec.Freq > 0 ? deviceSpec.Freq : DefaultSampleRate;
        var pulseFrequency = frequency is > 0
            ? Math.Clamp(frequency.Value, 20, 120)
            : DefaultPulseFrequency;
        var pulseDurationMs = durationMs is > 0
            ? (int)Math.Round(Math.Clamp(durationMs.Value, 10, 1000))
            : DefaultPulseDurationMs;
        var pulseVolume = volume is { } configuredVolume && double.IsFinite(configuredVolume)
            ? Math.Clamp(configuredVolume, 0, 1)
            : DefaultTestVolume;
        var pulseFrames = sampleRate * pulseDurationMs / 1000;
        var fadeFrames = Math.Min(sampleRate * FadeDurationMs / 1000, pulseFrames / 2);
        long renderedFrames = 0;
        var callback = new SDL.AudioStreamCallback((_, stream, additionalAmount, _) =>
        {
            var frameCount = additionalAmount / (channelCount * sizeof(float));
            if (frameCount <= 0)
            {
                return;
            }

            var sampleCount = frameCount * channelCount;
            var samples = new float[sampleCount];
            for (var frame = 0; frame < frameCount; frame++)
            {
                var pulseFrame = renderedFrames++;
                if (pulseFrame >= pulseFrames)
                {
                    continue;
                }

                var envelope = Math.Min(1.0, pulseFrame / (double)fadeFrames);
                envelope = Math.Min(envelope, (pulseFrames - pulseFrame) / (double)fadeFrames);
                var phase = 2 * Math.PI * pulseFrequency * pulseFrame / sampleRate;
                var sample = (float)(Math.Sin(phase) * PulseAmplitude * pulseVolume * envelope);
                if (testAllChannels)
                {
                    for (var channelIndex = 0; channelIndex < channelCount; channelIndex++)
                    {
                        samples[frame * channelCount + channelIndex] = sample;
                    }
                }
                else
                {
                    foreach (var channelIndex in selectedChannels)
                    {
                        samples[frame * channelCount + channelIndex] = sample;
                    }
                }
            }

            SDL.PutAudioStreamData(
                stream,
                MemoryMarshal.Cast<float, byte>(samples.AsSpan()),
                sampleCount * sizeof(float));
        });

        var spec = new SDL.AudioSpec
        {
            Format = SDL.AudioFormat.AudioF32LE,
            Channels = channelCount,
            Freq = sampleRate,
        };

        var audioStream = SDL.OpenAudioDeviceStream(deviceInstance, in spec, callback, IntPtr.Zero);
        if (audioStream == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"Failed to open audio stream for '{deviceId}': {SDL.GetError()}");
        }

        try
        {
            if (!SDL.ResumeAudioStreamDevice(audioStream))
            {
                throw new InvalidOperationException(
                    $"Failed to start audio stream for '{deviceId}': {SDL.GetError()}");
            }

            await Task.Delay(pulseDurationMs + 100);
        }
        finally
        {
            SDL.PauseAudioStreamDevice(audioStream);
            SDL.DestroyAudioStream(audioStream);
        }
    }
}
