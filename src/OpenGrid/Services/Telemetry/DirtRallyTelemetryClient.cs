using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Runtime.InteropServices;
using Serilog;
using OpenGrid.Models;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.Services.Telemetry;

public class DirtRallyTelemetryClient : ITelemetryClient
{
    private const int DefaultPort = 20777;
    private const int MinimumPacketSize = 256;
    private static readonly int PacketSize = Marshal.SizeOf<DirtRallyUdpData>();
    private static readonly IPAddress BroadcastAddress = IPAddress.Parse("127.0.0.1");

    private UdpClient? _udpClient;
    private bool IsConnected => _udpClient?.Available > 0;

    public int Port { get; }

    public DirtRallyTelemetryClient() : this(DefaultPort)
    {
    }

    public DirtRallyTelemetryClient(int port)
    {
        Port = port;
    }

    public async Task<bool> ConnectAsync(CancellationToken cancellationToken)
    {
        try
        {
            _udpClient = new UdpClient(new IPEndPoint(BroadcastAddress, Port));
            Log.Information("DirtRallyTelemetryClient: Listening on UDP port {Port}", Port);

            while (!cancellationToken.IsCancellationRequested)
            {
                if (IsConnected)
                {
                    return true;
                }

                await Task.Delay(1000, cancellationToken);
            }
        }
        catch (Exception e)
        {
            Log.Error(e, "DirtRallyTelemetryClient: Failed to bind to UDP port {Port}", Port);
        }

        return false;
    }

    public void Stop()
    {
        if (_udpClient == null)
        {
            return;
        }

        try
        {
            _udpClient.Close();
            _udpClient.Dispose();
        }
        catch (Exception e)
        {
            Log.Error(e, "DirtRallyTelemetryClient: Error closing UDP client");
        }

        _udpClient = null;
    }

    public TelemetryRecord? ReadTelemetry()
    {
        if (!IsConnected)
        {
            return null;
        }

        try
        {
            if (_udpClient!.Available < MinimumPacketSize)
            {
                return null;
            }

            var remoteEp = new IPEndPoint(BroadcastAddress, Port);
            var data = _udpClient.Receive(ref remoteEp);

            if (data.Length < MinimumPacketSize)
            {
                return null;
            }

            // Drain stale packets to get the latest
            while (_udpClient.Available >= MinimumPacketSize)
            {
                data = _udpClient.Receive(ref remoteEp);
                if (data.Length < MinimumPacketSize)
                    return null;
            }

            if (IsResetPacket(data))
            {
                return null;
            }

            var buffer = data.Length >= PacketSize ? data : PadToStructSize(data);
            var packet = MemoryMarshal.Read<DirtRallyUdpData>(buffer.AsSpan());

            var carKey = (packet.MaxRPM, packet.IdleRPM, packet.MaxGears);

            return new TelemetryRecord
            {
                Timestamp = DateTime.UtcNow,
                Car = DirtRallyCars.Get(carKey),
                Track = Track.Create("dirt_rally_generic_track"),
                SpeedKmh = packet.Speed * 3.6f,
                WheelSpeeds = new TireStats(packet.WheelSpeedFL, packet.WheelSpeedFR, packet.WheelSpeedRL, packet.WheelSpeedRR),
                SuspensionTravel = new TireStats(
                    packet.SuspensionPositionFL,
                    packet.SuspensionPositionFR,
                    packet.SuspensionPositionRL,
                    packet.SuspensionPositionRR),
                SuspensionVelocity = new TireStats(
                    packet.SuspensionVelocityFL,
                    packet.SuspensionVelocityFR,
                    packet.SuspensionVelocityRL,
                    packet.SuspensionVelocityRR),
                Gas = packet.Throttle,
                Brake = packet.Brake,
                Clutch = packet.Clutch,
                SteerAngle = packet.Steering,
                CurrentGear = MapGear((int)packet.Gear),
                EngineRpm = packet.EngineRPM * 10f,
                MaxRpm = packet.MaxRPM * 10f,
                Abs = packet.AntiLockBrakes,
                Tc = packet.TractionControl,
                Fuel = packet.FuelInTank,
                LapTime = TimeSpan.FromSeconds(packet.LapTime),
                LastLapTime = TimeSpan.FromSeconds(packet.LastLapTime),
                CurrentLap = (int)packet.Lap,
                Distance = packet.Distance,
                Position = (int)packet.RacePos,
                SessionType = SessionType.Race,
                TirePressures = new TireStats(packet.TirePressureFL, packet.TirePressureFR, packet.TirePressureRL,
                    packet.TirePressureRR),
                CarPosition = new Vector3(packet.PosX, packet.PosY, packet.PosZ),
                GForceLat = packet.GForceLat,
                GForceLon = packet.GForceLon,
                SectorIndex = (int)packet.Sector,
                LastSectorTime = (int)packet.Sector switch
                {
                    2 => TimeSpan.FromSeconds(packet.Sector1Time),
                    3 => TimeSpan.FromSeconds(packet.Sector2Time),
                    _ => TimeSpan.Zero,
                },
            };
        }
        catch (Exception ex)
        {
            Log.Error(ex, "DirtRallyTelemetryClient: Error reading telemetry");
            return null;
        }
    }

    private static byte[] PadToStructSize(byte[] data)
    {
        var padded = new byte[PacketSize];
        Array.Copy(data, padded, data.Length);
        return padded;
    }

    private static Gear MapGear(int gear)
    {
        return gear switch
        {
            -1 => Gear.R,
            0 => Gear.N,
            1 => Gear.N1,
            2 => Gear.N2,
            3 => Gear.N3,
            4 => Gear.N4,
            5 => Gear.N5,
            6 => Gear.N6,
            7 =>  Gear.N7,
            8 => Gear.N8,
            _ => Gear.N,
        };
    }

    private static bool IsResetPacket(byte[] data)
    {
        for (var i = 0; i < data.Length; i++)
        {
            if (i != 0)
            {
                return false;
            }
        }

        return true;
    }
}
