using System.Runtime.InteropServices;
using OpenGrid.Services.Devices;
using SDL3;

namespace OpenGrid.Services.Sound;

internal static class BassShakerChannelTester
{
    private const int DefaultSampleRate = 48000;
    private const int PulseDurationMs = 220;
    private const int FadeDurationMs = 20;
    private const double PulseFrequency = 70;
    private const double PulseAmplitude = 0.25;

    public static async Task TestChannelAsync(string deviceId, int channelIndex)
    {
        SdlAudio.EnsureInitialized();
        var deviceInstance = BassShakerOutput.ResolveDeviceInstance(deviceId);
        if (!SDL.GetAudioDeviceFormat(deviceInstance, out var deviceSpec, out _))
        {
            throw new InvalidOperationException(
                $"Failed to query audio device format for '{deviceId}': {SDL.GetError()}");
        }

        var channelCount = Math.Max(deviceSpec.Channels, 1);
        if ((uint)channelIndex >= (uint)channelCount)
        {
            throw new ArgumentOutOfRangeException(nameof(channelIndex));
        }

        var sampleRate = deviceSpec.Freq > 0 ? deviceSpec.Freq : DefaultSampleRate;
        var pulseFrames = sampleRate * PulseDurationMs / 1000;
        var fadeFrames = sampleRate * FadeDurationMs / 1000;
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
                var phase = 2 * Math.PI * PulseFrequency * pulseFrame / sampleRate;
                samples[frame * channelCount + channelIndex] =
                    (float)(Math.Sin(phase) * PulseAmplitude * envelope);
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

            await Task.Delay(PulseDurationMs + 100);
        }
        finally
        {
            SDL.PauseAudioStreamDevice(audioStream);
            SDL.DestroyAudioStream(audioStream);
        }
    }
}
