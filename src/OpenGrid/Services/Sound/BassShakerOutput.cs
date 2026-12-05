using System.Runtime.InteropServices;
using OpenGrid.Models;
using OpenGrid.Models.Telemetry;
using SDL3;
using Serilog;

namespace OpenGrid.Services.Sound;

internal sealed class BassShakerOutput : IDisposable
{
    private const double SmoothingTimeConstantSeconds = 0.004;
    private const double TwoPi = Math.PI * 2;
    private const int DefaultSampleRate = 48000;

    private readonly SDL.AudioStreamCallback _audioCallback;
    private readonly int _channelCount;
    private readonly double _sampleRate;
    private readonly double _smoothingAlpha;
    private IntPtr _stream;
    private float[] _buffer = [];
    private volatile InputChannel[] _channels;
    private double _deviceVolume;
    private IReadOnlyList<BassShakerInputSettings> _inputSettings;
    private Gear _lastGear;
    private string? _lastCarName;
    private bool _hasLastTelemetry;

    public BassShakerOutput(string deviceId, double deviceVolume, IReadOnlyList<BassShakerInputSettings> inputs)
    {
        var deviceInstance = ResolveDeviceInstance(deviceId);

        if (!SDL.GetAudioDeviceFormat(deviceInstance, out var deviceSpec, out _))
        {
            throw new InvalidOperationException($"Failed to query audio device format for '{deviceId}': {SDL.GetError()}");
        }

        _sampleRate = deviceSpec.Freq > 0 ? deviceSpec.Freq : DefaultSampleRate;
        _channelCount = Math.Clamp(deviceSpec.Channels, 1, 2);
        _smoothingAlpha = 1 - Math.Exp(-1 / (SmoothingTimeConstantSeconds * _sampleRate));
        Volatile.Write(ref _deviceVolume, deviceVolume);
        _channels = CreateChannels(inputs);
        _inputSettings = inputs;
        _audioCallback = OnAudioCallback;

        var spec = new SDL.AudioSpec
        {
            Format = SDL.AudioFormat.AudioF32LE,
            Channels = _channelCount,
            Freq = (int)_sampleRate,
        };

        _stream = SDL.OpenAudioDeviceStream(deviceInstance, ref spec, _audioCallback, IntPtr.Zero);
        if (_stream == IntPtr.Zero)
        {
            throw new InvalidOperationException($"Failed to open audio stream for '{deviceId}': {SDL.GetError()}");
        }

        if (!SDL.ResumeAudioStreamDevice(_stream))
        {
            var error = SDL.GetError();
            SDL.DestroyAudioStream(_stream);
            _stream = IntPtr.Zero;
            throw new InvalidOperationException($"Failed to start audio stream for '{deviceId}': {error}");
        }
    }

    public void Reconfigure(double deviceVolume, IReadOnlyList<BassShakerInputSettings> inputs)
    {
        Volatile.Write(ref _deviceVolume, deviceVolume);
        _channels = CreateChannels(inputs);
        _inputSettings = inputs;
    }

    public bool HasInputs(double deviceVolume, IReadOnlyList<BassShakerInputSettings> inputs)
    {
        if (_deviceVolume != deviceVolume)
        {
            return false;
        }

        var current = _inputSettings;
        if (current.Count != inputs.Count)
        {
            return false;
        }

        for (var i = 0; i < inputs.Count; i++)
        {
            var currentInput = current[i];
            var input = inputs[i];
            if (!ReferenceEquals(currentInput, input) || currentInput.Mappings.Count != input.Mappings.Count)
            {
                return false;
            }

            for (var j = 0; j < input.Mappings.Count; j++)
            {
                if (!ReferenceEquals(currentInput.Mappings[j], input.Mappings[j]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    public void ApplyTelemetry(TelemetryRecord telemetry)
    {
        var carChanged = _hasLastTelemetry &&
            !string.Equals(_lastCarName, telemetry.Car.Name, StringComparison.Ordinal);
        var gearChanged = _hasLastTelemetry && !carChanged && _lastGear != telemetry.CurrentGear;

        _lastGear = telemetry.CurrentGear;
        _lastCarName = telemetry.Car.Name;
        _hasLastTelemetry = true;

        foreach (var channel in _channels)
        {
            if (channel.Settings.Input == TelemetryInput.GearShift)
            {
                if (gearChanged && channel.Settings.IsEnabled)
                {
                    Volatile.Write(ref channel.ImpulseRemaining, channel.Settings.DurationMs / 1000.0);
                }

                continue;
            }

            var normalized = TelemetryInputResolver.GetNormalized(channel.Settings, channel.Mapping.Wheels, telemetry);
            Volatile.Write(ref channel.Normalized, normalized);
        }
    }

    public void ClearTelemetry()
    {
        _hasLastTelemetry = false;

        foreach (var channel in _channels)
        {
            Volatile.Write(ref channel.Normalized, 0);
            Volatile.Write(ref channel.ImpulseRemaining, 0);
        }
    }

    private void OnAudioCallback(IntPtr userdata, IntPtr stream, int additionalAmount, int totalAmount)
    {
        var bytesPerFrame = _channelCount * sizeof(float);
        var frameCount = additionalAmount / bytesPerFrame;
        if (frameCount <= 0)
        {
            return;
        }

        var sampleCount = frameCount * _channelCount;
        var buffer = _buffer.Length >= sampleCount ? _buffer : _buffer = new float[sampleCount];
        var channels = _channels;
        var deviceVolume = Volatile.Read(ref _deviceVolume);

        for (var frame = 0; frame < frameCount; frame++)
        {
            var leftSample = 0.0;
            var rightSample = 0.0;
            foreach (var channel in channels)
            {
                var targetGain = channel.Settings.IsEnabled
                    ? channel.Settings.Volume * ReadInputGain(channel)
                    : 0;
                channel.SmoothedGain += (targetGain - channel.SmoothedGain) * _smoothingAlpha;
                channel.Phase += TwoPi * channel.Settings.Frequency / _sampleRate;
                if (channel.Phase > TwoPi)
                {
                    channel.Phase -= TwoPi;
                }

                var value = channel.SmoothedGain * Math.Sin(channel.Phase);
                switch (channel.Mapping.Channel)
                {
                    case BassShakerChannel.Right:
                        rightSample += value;
                        break;
                    case BassShakerChannel.Left:
                        leftSample += value;
                        break;
                    default:
                        leftSample += value;
                        rightSample += value;
                        break;
                }
            }

            var frameIndex = frame * _channelCount;
            buffer[frameIndex] = (float)Math.Clamp(leftSample * deviceVolume, -1, 1);
            if (_channelCount == 2)
            {
                buffer[frameIndex + 1] = (float)Math.Clamp(rightSample * deviceVolume, -1, 1);
            }
        }

        SDL.PutAudioStreamData(stream, MemoryMarshal.Cast<float, byte>(buffer.AsSpan(0, sampleCount)), sampleCount * sizeof(float));
    }

    private double ReadInputGain(InputChannel channel)
    {
        if (channel.Settings.Input != TelemetryInput.GearShift)
        {
            return Volatile.Read(ref channel.Normalized);
        }

        var remaining = ConsumeImpulse(channel);
        if (remaining <= 0)
        {
            return 0;
        }

        var duration = channel.Settings.DurationMs / 1000.0;
        return duration > 0 ? Math.Clamp(remaining / duration, 0, 1) : 0;
    }

    /// <summary>
    /// Advances the impulse envelope by one sample. Uses compare-exchange so a
    /// gear shift that arrives while the audio thread is advancing the envelope
    /// is not lost.
    /// </summary>
    private double ConsumeImpulse(InputChannel channel)
    {
        var step = 1.0 / _sampleRate;

        while (true)
        {
            var remaining = Volatile.Read(ref channel.ImpulseRemaining);
            if (remaining <= 0)
            {
                return 0;
            }

            var next = Math.Max(0, remaining - step);
            if (Interlocked.CompareExchange(ref channel.ImpulseRemaining, next, remaining) == remaining)
            {
                return next;
            }
        }
    }

    private static InputChannel[] CreateChannels(IReadOnlyList<BassShakerInputSettings> inputs)
    {
        return inputs
            .SelectMany(static input => input.Mappings
                .Select(mapping => new InputChannel(input, mapping)))
            .ToArray();
    }

    private static uint ResolveDeviceInstance(string deviceId)
    {
        var deviceIds = SDL.GetAudioPlaybackDevices(out var count) ?? [];
        foreach (var id in deviceIds)
        {
            if (!SDL.IsAudioDevicePhysical(id))
            {
                continue;
            }

            if (string.Equals(SDL.GetAudioDeviceName(id), deviceId, StringComparison.OrdinalIgnoreCase))
            {
                return id;
            }
        }

        throw new InvalidOperationException($"Audio output device '{deviceId}' not found");
    }

    public void Dispose()
    {
        var stream = Interlocked.Exchange(ref _stream, IntPtr.Zero);
        if (stream == IntPtr.Zero)
        {
            return;
        }

        try
        {
            SDL.PauseAudioStreamDevice(stream);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to stop bass shaker stream");
        }

        try
        {
            SDL.DestroyAudioStream(stream);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to dispose bass shaker stream");
        }
    }

    private sealed class InputChannel(BassShakerInputSettings settings, BassShakerMapping mapping)
    {
        public BassShakerInputSettings Settings { get; } = settings;
        public BassShakerMapping Mapping { get; } = mapping;
        public double Normalized;
        public double ImpulseRemaining;
        public double SmoothedGain;
        public double Phase;
    }
}
