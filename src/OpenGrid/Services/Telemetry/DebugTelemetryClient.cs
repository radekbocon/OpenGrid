using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.Services.Telemetry;

public class DebugTelemetryClient : ITelemetryClient
{
    private const string ScenarioResourceName = "OpenGrid.DebugTelemetrySession.json";
    private static readonly DebugTelemetryScenario Scenario = LoadScenario();

    private readonly Stopwatch _playbackTimer = new();
    private bool _connected;

    public Task<bool> ConnectAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(false);
        }

        _playbackTimer.Restart();
        _connected = true;
        return Task.FromResult(true);
    }

    public void Stop()
    {
        _connected = false;
        _playbackTimer.Reset();
    }

    public TelemetryRecord? ReadTelemetry()
    {
        if (!_connected)
        {
            return null;
        }

        var elapsed = _playbackTimer.Elapsed.TotalSeconds;
        var loopCount = (int)(elapsed / Scenario.DurationSeconds);
        var playbackTime = elapsed % Scenario.DurationSeconds;
        var sample = GetSampleAt(playbackTime);
        var speedMps = sample.SpeedKmh / 3.6f;
        var firstSample = Scenario.Samples[0];
        var fuelBurnPerSecond = (firstSample.Fuel - Scenario.Samples[^1].Fuel) / (float)Scenario.DurationSeconds;
        var fuel = Math.Max(0f, firstSample.Fuel - (float)elapsed * fuelBurnPerSecond);
        var frontWheelSpeed = speedMps * (1f + sample.FrontWheelSlipRatio);
        var rearWheelSpeed = speedMps * (1f + sample.RearWheelSlipRatio);

        return new TelemetryRecord
        {
            Timestamp = DateTime.UtcNow,
            Car = Car.Create(Scenario.CarName),
            Track = Track.Create(Scenario.TrackName),
            SessionType = Scenario.SessionType,
            CurrentLap = Scenario.CurrentLap + loopCount,
            SpeedKmh = sample.SpeedKmh,
            Gas = sample.Gas,
            Brake = sample.Brake,
            Clutch = 0f,
            SteerAngle = sample.SteerAngle,
            Fuel = fuel,
            CurrentGear = (Gear)sample.Gear,
            EngineRpm = sample.EngineRpm,
            TireTemperatures = TireStats.FromArray(Scenario.TireTemperatures),
            WheelSpeeds = new TireStats(frontWheelSpeed, frontWheelSpeed, rearWheelSpeed, rearWheelSpeed),
            LapTime = TimeSpan.FromSeconds(playbackTime),
            LastLapTime = TimeSpan.FromSeconds(Scenario.LastLapTimeSeconds),
            BestLapTime = TimeSpan.FromSeconds(Scenario.BestLapTimeSeconds),
            DeltaLapTime = TimeSpan.Zero,
            IsDeltaPositive = false,
            Position = Scenario.StartingPosition,
            AbsSetting = Scenario.AbsSetting,
            Tc1Setting = Scenario.Tc1Setting,
            Tc2Setting = Scenario.Tc2Setting,
            Abs = sample.Abs,
            Tc = sample.Tc,
            EngineMap = Scenario.EngineMap,
            BrakeBias = Scenario.BrakeBias,
            Distance = sample.Distance - firstSample.Distance,
            MaxRpm = Scenario.MaxRpm,
            TirePressures = TireStats.FromArray(Scenario.TirePressures),
            IsValidLap = true,
            SectorIndex = 0,
            LastSectorTime = TimeSpan.Zero,
            GForceLat = sample.GForceLat,
            GForceLon = sample.GForceLon,
            CarPosition = new Vector3(sample.Position.X, sample.Position.Y, sample.Position.Z),
            IsPitLimiterOn = false,
            IsBlueFlagOn = false,
            IsYellowFlagOn = false,
            IsAbsActive = sample.Abs > 0f,
            IsTcActive = sample.Tc > 0f,
        };
    }

    private static DebugTelemetrySample GetSampleAt(double playbackTime)
    {
        var samples = Scenario.Samples;
        var nextIndex = 1;
        while (nextIndex < samples.Count && samples[nextIndex].TimeSeconds < playbackTime)
        {
            nextIndex++;
        }

        var previous = samples[nextIndex - 1];
        var next = samples[nextIndex];
        var amount = (float)((playbackTime - previous.TimeSeconds) / (next.TimeSeconds - previous.TimeSeconds));

        return new DebugTelemetrySample
        {
            SpeedKmh = Lerp(previous.SpeedKmh, next.SpeedKmh, amount),
            Gas = Lerp(previous.Gas, next.Gas, amount),
            Brake = Lerp(previous.Brake, next.Brake, amount),
            SteerAngle = Lerp(previous.SteerAngle, next.SteerAngle, amount),
            Gear = amount < 0.5f ? previous.Gear : next.Gear,
            EngineRpm = Lerp(previous.EngineRpm, next.EngineRpm, amount),
            Fuel = Lerp(previous.Fuel, next.Fuel, amount),
            Distance = Lerp(previous.Distance, next.Distance, amount),
            Abs = Lerp(previous.Abs, next.Abs, amount),
            Tc = Lerp(previous.Tc, next.Tc, amount),
            FrontWheelSlipRatio = Lerp(previous.FrontWheelSlipRatio, next.FrontWheelSlipRatio, amount),
            RearWheelSlipRatio = Lerp(previous.RearWheelSlipRatio, next.RearWheelSlipRatio, amount),
            GForceLat = Lerp(previous.GForceLat, next.GForceLat, amount),
            GForceLon = Lerp(previous.GForceLon, next.GForceLon, amount),
            Position = new DebugTelemetryPosition
            {
                X = Lerp(previous.Position.X, next.Position.X, amount),
                Y = Lerp(previous.Position.Y, next.Position.Y, amount),
                Z = Lerp(previous.Position.Z, next.Position.Z, amount),
            },
        };
    }

    private static float Lerp(float start, float end, float amount)
    {
        return start + (end - start) * amount;
    }

    private static DebugTelemetryScenario LoadScenario()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ScenarioResourceName)
                           ?? throw new InvalidOperationException($"Embedded debug telemetry scenario '{ScenarioResourceName}' was not found.");
        var scenario = JsonSerializer.Deserialize<DebugTelemetryScenario>(stream, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() },
        }) ?? throw new InvalidOperationException("The debug telemetry scenario is empty.");

        if (scenario.DurationSeconds <= 0
            || scenario.Samples.Count < 2
            || scenario.Samples[0].TimeSeconds != 0
            || scenario.Samples[^1].TimeSeconds < scenario.DurationSeconds
            || scenario.TireTemperatures.Length != 4
            || scenario.TirePressures.Length != 4)
        {
            throw new InvalidOperationException("The debug telemetry scenario has invalid timing or tire data.");
        }

        for (var index = 1; index < scenario.Samples.Count; index++)
        {
            if (scenario.Samples[index].TimeSeconds <= scenario.Samples[index - 1].TimeSeconds)
            {
                throw new InvalidOperationException("Debug telemetry sample times must be strictly increasing.");
            }
        }

        return scenario;
    }

    private sealed class DebugTelemetryScenario
    {
        public double DurationSeconds { get; set; }
        public string CarName { get; set; } = string.Empty;
        public string TrackName { get; set; } = string.Empty;
        public SessionType SessionType { get; set; }
        public int CurrentLap { get; set; }
        public int StartingPosition { get; set; }
        public float MaxRpm { get; set; }
        public float LastLapTimeSeconds { get; set; }
        public float BestLapTimeSeconds { get; set; }
        public int AbsSetting { get; set; }
        public int Tc1Setting { get; set; }
        public int Tc2Setting { get; set; }
        public int EngineMap { get; set; }
        public float BrakeBias { get; set; }
        public float[] TireTemperatures { get; set; } = [];
        public float[] TirePressures { get; set; } = [];
        public List<DebugTelemetrySample> Samples { get; set; } = [];
    }

    private sealed class DebugTelemetrySample
    {
        public double TimeSeconds { get; set; }
        public float SpeedKmh { get; set; }
        public float Gas { get; set; }
        public float Brake { get; set; }
        public float SteerAngle { get; set; }
        public int Gear { get; set; }
        public float EngineRpm { get; set; }
        public float Fuel { get; set; }
        public float Distance { get; set; }
        public float Abs { get; set; }
        public float Tc { get; set; }
        public float FrontWheelSlipRatio { get; set; }
        public float RearWheelSlipRatio { get; set; }
        public float GForceLat { get; set; }
        public float GForceLon { get; set; }
        public DebugTelemetryPosition Position { get; set; } = new();
    }

    private sealed class DebugTelemetryPosition
    {
        public DebugTelemetryPosition()
        {
        }

        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
    }
}
