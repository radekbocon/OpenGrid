using System.IO.Ports;
using Avalonia.Media;
using OpenGrid.Models;
using OpenGrid.Models.Telemetry;
using OpenGrid.Services.Telemetry;
using Serilog;

namespace OpenGrid.Services.Devices.Moza;

public interface IMozaDeviceService : IDisposable
{
    event EventHandler<string>? StatusChanged;

    Task InitializeDevicesAsync();
    Task ConfigureDeviceAsync(MozaSerialDevice device);
    void RemoveDevice(string deviceId);
}

/// <summary>
/// Owns the serial connections to MOZA devices and drives wheel/button LEDs
/// from game telemetry when the user opted in.
/// </summary>
public sealed class MozaDeviceService : IMozaDeviceService
{
    private const int MinSendIntervalMs = 1000 / 30;

    private readonly ITelemetryService _telemetryService;
    private readonly IDeviceService _deviceService;
    private readonly ISettingsService _settingsService;
    private readonly IRpmLedEffectService _rpmLedEffectService;
    private readonly Dictionary<string, MozaConnection> _connections = [];
    private readonly SemaphoreSlim _sync = new(1, 1);
    private readonly Lock _ledSync = new();

    private Task _ledUpdateTask = Task.CompletedTask;
    private LedTelemetrySnapshot? _pendingSnapshot;
    private LedTelemetrySnapshot? _currentSnapshot;
    private DateTime _lastSendTimestamp;
    private bool _disposed;

    private sealed record LedTelemetrySnapshot(TelemetryRecord? Telemetry, SteamGame? Game);

    public event EventHandler<string>? StatusChanged;

    public MozaDeviceService(
        ITelemetryService telemetryService,
        IDeviceService deviceService,
        ISettingsService settingsService,
        IRpmLedEffectService rpmLedEffectService)
    {
        _telemetryService = telemetryService;
        _deviceService = deviceService;
        _settingsService = settingsService;
        _rpmLedEffectService = rpmLedEffectService;

        _telemetryService.TelemetryReceived += OnTelemetryReceived;
        _telemetryService.TelemetryStatusChanged += OnTelemetryStatusChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;
        _deviceService.DeviceSettingsChanged += OnDeviceSettingsChanged;
    }

    public async Task InitializeDevicesAsync()
    {
        try
        {
            await _sync.WaitAsync().ConfigureAwait(false);

            if (_disposed)
            {
                return;
            }

            var activeDevices = _deviceService.GetPersistedDevices()
                .OfType<MozaSerialDevice>()
                .Where(device => device.IsLedActive())
                .ToList();

            foreach (var deviceId in _connections.Keys.Except(activeDevices.Select(x => x.Id)).ToList())
            {
                RemoveConnection(deviceId);
            }

            foreach (var device in activeDevices)
            {
                await GetOrCreateConnectionAsync(device).ConfigureAwait(false);
            }
        }
        finally
        {
            _sync.Release();
        }
    }

    public async Task ConfigureDeviceAsync(MozaSerialDevice device)
    {
        try
        {
            await _sync.WaitAsync().ConfigureAwait(false);

            if (_disposed)
            {
                return;
            }

            Log.Debug(
                "Configuring MOZA device {DeviceId} ({Name}): enabled={Enabled}, leds={DriveLeds}, category={Category}",
                device.Id,
                device.Name,
                device.IsEnabled,
                device.DriveLedsWithTelemetry,
                device.Category);

            if (device.IsLedActive())
            {
                await GetOrCreateConnectionAsync(device).ConfigureAwait(false);
            }
            else
            {
                RemoveConnection(device.Id);
            }
        }
        finally
        {
            _sync.Release();
        }
    }

    private void OnDeviceSettingsChanged(IDevice device)
    {
        if (device is MozaSerialDevice mozaDevice)
        {
            ConfigureDeviceAsync(mozaDevice).FireAndForgetSafe();
        }
    }

    public void RemoveDevice(string deviceId)
    {
        Task.Run(async () =>
        {
            await _sync.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!_disposed)
                {
                    RemoveConnection(deviceId);
                }
            }
            finally
            {
                _sync.Release();
            }
        }).FireAndForgetSafe();
    }

    private async Task GetOrCreateConnectionAsync(MozaSerialDevice device)
    {
        await Task.Run(() =>
        {
            var snapshot = Volatile.Read(ref _currentSnapshot);

            if (_connections.TryGetValue(device.Id, out var connection))
            {
                connection.UpdateDevice(device);
                connection.Open();
                SendLedsToConnection(connection, snapshot);
                return;
            }

            connection = new MozaConnection(device, OnConnectionStatusChanged, GetInitialRpmFrame, GetInitialButtonFrame);
            _connections[device.Id] = connection;
            connection.Open();
            SendLedsToConnection(connection, snapshot);
        }).ConfigureAwait(false);
    }

    private IReadOnlyList<Color> GetInitialRpmFrame(MozaSerialDevice device)
    {
        return _rpmLedEffectService.GetInitialLeds(device.RpmLedCount, device.DefaultLedPresetId, device.LedOverrides)
               ?? Enumerable.Repeat(RpmLedSegment.OffLed, device.RpmLedCount).ToList();
    }

    private static int GetButtonWireLedCount(MozaSerialDevice device) => Math.Max(Math.Clamp(device.ButtonLedCount, 1, 16), 10);

    private IReadOnlyList<Color> GetInitialButtonFrame(MozaSerialDevice device)
    {
        var count = GetButtonWireLedCount(device);
        return _rpmLedEffectService.GetInitialLeds(count, device.DefaultButtonLedPresetId, device.ButtonLedOverrides)
               ?? Enumerable.Repeat(RpmLedSegment.OffLed, count).ToList();
    }

    private void RemoveConnection(string deviceId)
    {
        if (!_connections.Remove(deviceId, out var connection))
        {
            return;
        }

        _rpmLedEffectService.Reset(deviceId);
        _rpmLedEffectService.Reset(GetButtonStateKey(deviceId));
        connection.Close();
        connection.Dispose();
    }

    private void OnConnectionStatusChanged(string deviceId)
    {
        StatusChanged?.Invoke(this, deviceId);
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        InitializeDevicesAsync().FireAndForgetSafe();
    }

    private void OnTelemetryReceived(object? sender, TelemetryEventArgs e)
    {
        try
        {
            var snapshot = new LedTelemetrySnapshot(e.Telemetry, e.Game);
            Volatile.Write(ref _currentSnapshot, snapshot);

            var now = DateTime.Now;
            var minInterval = TimeSpan.FromMilliseconds(MinSendIntervalMs);
            if (now - _lastSendTimestamp < minInterval)
            {
                return;
            }

            _lastSendTimestamp = now;
            QueueLedUpdate(snapshot);
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Error sending LEDs");
        }
    }

    private void OnTelemetryStatusChanged(object? sender, TelemetryConnectionStatus status)
    {
        Log.Debug("MOZA LED telemetry status changed to {Status}", status);

        if (status == TelemetryConnectionStatus.Connected)
        {
            return;
        }

        // Do not write an all-zero bitmask here. A zero frame switches the wheel
        // to the live LED pipeline with no lit LEDs, which is seen as all LEDs
        // going dark. Leaving the port alone lets the wheel keep/return to the
        // idle colours configured in Pit House or on the wheel itself.
        Volatile.Write(ref _currentSnapshot, null);
        lock (_ledSync)
        {
            _pendingSnapshot = null;
        }
    }

    private void QueueLedUpdate(LedTelemetrySnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        // Telemetry ticks at 240 Hz. Keep only the newest frame and coalesce
        // writes into one background worker so the UI thread never waits on a
        // serial port or on the connection lock.
        lock (_ledSync)
        {
            _pendingSnapshot = snapshot;
            if (!_ledUpdateTask.IsCompleted)
            {
                return;
            }

            _ledUpdateTask = Task.Run(ProcessLedUpdatesAsync);
        }
    }

    private async Task ProcessLedUpdatesAsync()
    {
        try
        {
            while (!_disposed)
            {
                LedTelemetrySnapshot snapshot;
                lock (_ledSync)
                {
                    if (_pendingSnapshot is null)
                    {
                        return;
                    }

                    snapshot = _pendingSnapshot;
                    _pendingSnapshot = null;
                }

                await SendLedsAsync(snapshot).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Error sending LEDs");
        }
    }

    private async Task SendLedsAsync(LedTelemetrySnapshot snapshot)
    {
        List<MozaConnection> connections;
        await _sync.WaitAsync().ConfigureAwait(false);
        try
        {
            connections = _connections.Values.ToList();
        }
        finally
        {
            _sync.Release();
        }

        foreach (var connection in connections)
        {
            SendLedsToConnection(connection, snapshot);
        }
    }

    private void SendLedsToConnection(MozaConnection connection, LedTelemetrySnapshot? snapshot)
    {
        if (snapshot?.Telemetry is null)
        {
            return;
        }

        if (connection.Device.IsRpmLedActive())
        {
            var rpmLeds = _rpmLedEffectService.Evaluate(
                connection.Device.Id,
                connection.Device.RpmLedCount,
                connection.Device.DefaultLedPresetId,
                connection.Device.LedOverrides,
                snapshot.Telemetry,
                snapshot.Game);
            if (rpmLeds is not null)
            {
                connection.WriteRpmFrame(rpmLeds, connection.Device.RpmLedCount);
            }
        }

        if (connection.Device.IsButtonLedActive())
        {
            // MOZA button LED group uses 10 logical slots on common wheels; 6-button
            // wheels have buttons mapped across those slots (not contiguous 0..5).
            var buttonLedCount = GetButtonWireLedCount(connection.Device);
            var buttonLeds = _rpmLedEffectService.Evaluate(
                GetButtonStateKey(connection.Device.Id),
                buttonLedCount,
                connection.Device.DefaultButtonLedPresetId,
                connection.Device.ButtonLedOverrides,
                snapshot.Telemetry,
                snapshot.Game);
            if (buttonLeds is not null)
            {
                connection.WriteButtonFrame(buttonLeds, buttonLedCount);
            }
        }
    }

    private static string GetButtonStateKey(string deviceId) => $"{deviceId}:buttons";

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, true))
        {
            return;
        }

        lock (_ledSync)
        {
            _pendingSnapshot = null;
        }

        _telemetryService.TelemetryReceived -= OnTelemetryReceived;
        _telemetryService.TelemetryStatusChanged -= OnTelemetryStatusChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _deviceService.DeviceSettingsChanged -= OnDeviceSettingsChanged;

        Task.Run(async () =>
        {
            await _sync.WaitAsync().ConfigureAwait(false);
            try
            {
                foreach (var deviceId in _connections.Keys.ToList())
                {
                    RemoveConnection(deviceId);
                }
            }
            finally
            {
                _sync.Release();
            }
        }).FireAndForgetSafe();
    }

    private sealed class MozaConnection
    {
        private readonly SerialPort _port;
        private readonly Action<string> _statusChanged;
        private readonly Func<MozaSerialDevice, IReadOnlyList<Color>> _getInitialRpmFrame;
        private readonly Func<MozaSerialDevice, IReadOnlyList<Color>> _getInitialButtonFrame;
        private readonly Lock _writeLock = new();
        private DeviceConnectionStatus _status = DeviceConnectionStatus.Disconnected;
        private byte[]? _lastRpmLedFrame;
        private uint _lastRpmActiveMask;
        private byte[]? _lastButtonLedFrame;
        private uint _lastButtonActiveMask;
        private bool _ledsInitialized;
        private byte? _previousTelemetryMode;
        private string? _lastRpmColorSignature;
        private string? _lastButtonColorSignature;

        public MozaConnection(
            MozaSerialDevice device,
            Action<string> statusChanged,
            Func<MozaSerialDevice, IReadOnlyList<Color>> getInitialRpmFrame,
            Func<MozaSerialDevice, IReadOnlyList<Color>> getInitialButtonFrame)
        {
            Device = device;
            _statusChanged = statusChanged;
            _getInitialRpmFrame = getInitialRpmFrame;
            _getInitialButtonFrame = getInitialButtonFrame;
            _port = new SerialPort(device.PortName, MozaProtocol.BaudRate)
            {
                ReadTimeout = 1000,
                WriteTimeout = 1000,
            };
        }

        public MozaSerialDevice Device { get; private set; }

        private bool IsDevicePresent() => MozaSerialPortEnumerator.IsPortPresent(Device.PortName);

        public void UpdateDevice(MozaSerialDevice device)
        {
            if (ReferenceEquals(Device, device))
            {
                return;
            }

            Device = device;
            if (_port.PortName != device.PortName)
            {
                Close();
                _port.PortName = device.PortName;
            }
        }

        public void Open()
        {
            lock (_writeLock)
            {
                if (!IsDevicePresent())
                {
                    ClosePort();
                    return;
                }

                OpenPort();
            }
        }

        public void WriteRpmFrame(RpmLedEffectSnapshot snapshot, int totalLedCount)
        {
            WriteLedFrame(
                snapshot,
                totalLedCount,
                MozaProtocol.WheelRpmLedGroup,
                ref _lastRpmColorSignature,
                ref _lastRpmActiveMask,
                ref _lastRpmLedFrame);
        }

        public void WriteButtonFrame(RpmLedEffectSnapshot snapshot, int totalLedCount)
        {
            WriteLedFrame(
                snapshot,
                totalLedCount,
                MozaProtocol.WheelButtonLedGroup,
                ref _lastButtonColorSignature,
                ref _lastButtonActiveMask,
                ref _lastButtonLedFrame);
        }

        private void WriteLedFrame(
            RpmLedEffectSnapshot snapshot,
            int totalLedCount,
            byte ledGroup,
            ref string? lastColorSignature,
            ref uint lastActiveMask,
            ref byte[]? lastLedFrame)
        {
            lock (_writeLock)
            {
                // Do not try to open or write to a stale by-id path when the
                // device has been unplugged. ClosePort keeps the status in sync
                // and clears the LED state so a replugged wheel is initialized.
                if (!IsDevicePresent())
                {
                    ClosePort();
                    return;
                }

                try
                {
                    ApplyColors(snapshot.Leds, totalLedCount, ledGroup, ref lastColorSignature);

                    var activeMask = snapshot.LightsOn ? BuildMask(snapshot.Leds, totalLedCount) : 0u;

                    // At zero RPM, send the all-off frame only once when the bar
                    // drains. Continuous zero frames keep the wheel in the live LED
                    // pipeline with nothing lit, hiding the configured LED colours.
                    var repeatedIdleFrame = activeMask == 0 && lastActiveMask == 0;
                    lastActiveMask = activeMask;

                    if (repeatedIdleFrame)
                    {
                        return;
                    }

                    var mask = activeMask > ushort.MaxValue ? ushort.MaxValue : (ushort)activeMask;
                    var frame = MozaProtocol.BuildWheelLedFrameLegacy(mask, ledGroup);

                    if (!frame.AsSpan().SequenceEqual(lastLedFrame))
                    {
                        lastLedFrame = frame;
                    }

                    if (!_port.IsOpen)
                    {
                        OpenPort();
                    }

                    if (_port.IsOpen)
                    {
                        _port.Write(frame, 0, frame.Length);
                    }
                }
                catch (Exception ex) when
                    (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    Log.Warning(ex, "Failed to write to MOZA device {Device} on {Port}", Device.Name, Device.PortName);
                    ClosePort();
                }
            }
        }

        public void Close()
        {
            lock (_writeLock)
            {
                RestoreWheelTelemetryMode();
                ClosePort();
            }
        }

        public void Dispose()
        {
            _port.Dispose();
        }

        /// <summary>
        /// Replays the active frame's exact LED colours into the wheel's
        /// volatile live colour buffer. This is the boxflat startup step that
        /// makes the bitmask frames light up in the configured colours.
        /// </summary>
        private void ApplyColors(IEnumerable<Color> leds, int totalLedCount, byte ledGroup, ref string? lastColorSignature)
        {
            if (!_port.IsOpen)
            {
                return;
            }

            var colors = RpmLedSegment.BuildColors(leds, totalLedCount);
            var signature = Convert.ToHexString(colors);
            if (signature == lastColorSignature)
            {
                return;
            }

            var ledCount = colors.Length / 3;
            for (var start = 0; start < ledCount; start += 5)
            {
                WriteRaw(MozaProtocol.BuildWheelColorChunkFrame(start, colors, ledGroup));
            }

            lastColorSignature = signature;
        }

        private static uint BuildMask(IEnumerable<Color> leds, int totalLedCount)
        {
            uint mask = 0;
            var index = 0;
            var max = Math.Clamp(totalLedCount, 0, 32);

            foreach (var led in leds)
            {
                if (index >= max)
                {
                    break;
                }

                if (led != RpmLedSegment.OffLed)
                {
                    mask |= 1u << index;
                }

                index++;
            }

            return mask;
        }

        /// <summary>
        /// The wheel's live LED frame buffer is volatile. Match boxflat's
        /// startup order: clear frames, telemetry mode on, then configured
        /// colours. Only after that do telemetry bitmasks light LEDs.
        /// </summary>
        private void InitializeWheelLeds()
        {
            if (_ledsInitialized)
            {
                return;
            }

            _ledsInitialized = true;

            try
            {
                var mode = ReadWheelValue(
                    MozaProtocol.BuildWheelTelemetryModeReadFrame(),
                    [MozaProtocol.WheelTelemetryModeCommand, MozaProtocol.WheelRpmLedGroup],
                    1);

                if (mode is { Length: 1 })
                {
                    _previousTelemetryMode = mode[0];
                }
                else
                {
                    Log.Debug("Could not read MOZA wheel telemetry mode on {Port}", Device.PortName);
                }

                if (Device.IsRpmLedActive())
                {
                    WriteRaw(MozaProtocol.BuildWheelLedFrameLegacy(0, MozaProtocol.WheelRpmLedGroup));
                }

                if (Device.IsButtonLedActive())
                {
                    WriteRaw(MozaProtocol.BuildWheelLedFrameLegacy(0, MozaProtocol.WheelButtonLedGroup));
                }

                if (_previousTelemetryMode is { } previousMode &&
                    previousMode != MozaProtocol.WheelTelemetryModeActive)
                {
                    WriteTelemetryMode(MozaProtocol.WheelTelemetryModeActive);
                    Log.Debug(
                        "Switched MOZA wheel on {Port} to telemetry LED mode (was {PreviousMode})",
                        Device.PortName,
                        previousMode);
                }
                else if (_previousTelemetryMode is null)
                {
                    // Still request telemetry mode; some wheels don't answer
                    // the read but accept the write.
                    WriteTelemetryMode(MozaProtocol.WheelTelemetryModeActive);
                    Log.Debug("Requested telemetry LED mode on {Port}", Device.PortName);
                }

                if (Device.IsRpmLedActive())
                {
                    ApplyColors(_getInitialRpmFrame(Device), Device.RpmLedCount, MozaProtocol.WheelRpmLedGroup, ref _lastRpmColorSignature);
                }

                if (Device.IsButtonLedActive())
                {
                    ApplyColors(_getInitialButtonFrame(Device), GetButtonWireLedCount(Device), MozaProtocol.WheelButtonLedGroup, ref _lastButtonColorSignature);
                }
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Failed to initialize MOZA wheel LEDs on {Port}", Device.PortName);
            }
        }

        private byte[]? ReadWheelValue(byte[] request, byte[] expectedPrefix, int valueLength)
        {
            var originalTimeout = _port.ReadTimeout;
            _port.ReadTimeout = 150;

            try
            {
                WriteRaw(request);

                var expectedGroup = MozaProtocol.ResponseGroup(request[2]);
                var expectedDevice = MozaProtocol.ResponseDevice(request[3]);
                var deadline = DateTime.Now + TimeSpan.FromMilliseconds(500);

                while (DateTime.Now < deadline)
                {
                    var frame = ReadFrame(deadline);
                    if (frame is null || frame.Length < 5 || frame[1] < expectedPrefix.Length + valueLength)
                    {
                        continue;
                    }

                    if (frame[2] != expectedGroup || frame[3] != expectedDevice)
                    {
                        continue;
                    }

                    var payload = frame.AsSpan(4, frame[1]);
                    if (!payload[..expectedPrefix.Length].SequenceEqual(expectedPrefix))
                    {
                        continue;
                    }

                    var value = payload.Slice(expectedPrefix.Length, valueLength).ToArray();
                    Log.Debug(
                        "MOZA wheel response on {Port}: {Frame}",
                        Device.PortName,
                        Convert.ToHexString(frame));
                    return value;
                }

                return null;
            }
            finally
            {
                _port.ReadTimeout = originalTimeout;
            }
        }

        private byte[]? ReadFrame(DateTime deadline)
        {
            int? pendingStart = null;

            while (DateTime.Now < deadline || pendingStart is not null)
            {
                var start = pendingStart ?? ReadByte();
                pendingStart = null;

                if (start != MozaProtocol.MessageStart)
                {
                    continue;
                }

                var length = ReadByte();
                if (length < 2 || length > 64)
                {
                    continue;
                }

                var frame = new byte[length + 5];
                frame[0] = MozaProtocol.MessageStart;
                frame[1] = (byte)length;

                var index = 2;
                while (index < frame.Length)
                {
                    var value = ReadByte();
                    if (value < 0)
                    {
                        return null;
                    }

                    if (value != MozaProtocol.MessageStart)
                    {
                        frame[index++] = (byte)value;
                        continue;
                    }

                    var next = ReadByte();
                    if (next == MozaProtocol.MessageStart)
                    {
                        frame[index++] = MozaProtocol.MessageStart;
                        continue;
                    }

                    // A lone 0x7E starts the next frame. Resynchronise with it.
                    pendingStart = next;
                    break;
                }

                if (index == frame.Length)
                {
                    return frame;
                }
            }

            return null;
        }

        private int ReadByte()
        {
            try
            {
                return _port.ReadByte();
            }
            catch (Exception ex) when (ex is TimeoutException or InvalidOperationException)
            {
                return -1;
            }
        }

        private void WriteRaw(byte[] frame)
        {
            if (!_port.IsOpen)
            {
                throw new InvalidOperationException("MOZA serial port is not open");
            }

            // The port can disappear between the WriteFrame presence check and
            // a later chunk/initialize write. Never write to a vanished device.
            if (!IsDevicePresent())
            {
                throw new InvalidOperationException("MOZA serial device is not connected");
            }

            _port.Write(frame, 0, frame.Length);
        }

        private void RestoreWheelTelemetryMode()
        {
            if (_previousTelemetryMode is not { } previousMode ||
                previousMode == MozaProtocol.WheelTelemetryModeActive ||
                !_port.IsOpen ||
                !IsDevicePresent())
            {
                return;
            }

            try
            {
                WriteTelemetryMode(previousMode);
                Log.Debug(
                    "Restored MOZA wheel telemetry mode {Mode} on {Port}",
                    previousMode,
                    Device.PortName);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Failed to restore MOZA wheel telemetry mode on {Port}", Device.PortName);
            }
        }

        private void WriteTelemetryMode(byte mode)
        {
            // Different wheel/button LED groups can require their own telemetry-mode write.
            // Send for the active group(s); keep RPM as a safe fallback.
            if (Device.IsRpmLedActive() || !Device.IsButtonLedActive())
            {
                WriteRaw(MozaProtocol.BuildWheelTelemetryModeWriteFrame(mode, MozaProtocol.WheelRpmLedGroup));
            }

            if (Device.IsButtonLedActive())
            {
                WriteRaw(MozaProtocol.BuildWheelTelemetryModeWriteFrame(mode, MozaProtocol.WheelButtonLedGroup));
            }
        }

        private void OpenPort()
        {
            if (!IsDevicePresent())
            {
                ClosePort();
                return;
            }

            try
            {
                if (_port.IsOpen)
                {
                    SetStatus(DeviceConnectionStatus.Connected);
                    return;
                }

                _port.Open();
                SetStatus(DeviceConnectionStatus.Connected);
                Log.Information("Connected to MOZA device {Device} on {Port}", Device.Name, Device.PortName);
                InitializeWheelLeds();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Log.Warning(ex, "Failed to open MOZA serial port {Port}", Device.PortName);
                SetStatus(DeviceConnectionStatus.Disconnected);
            }
        }

        private void ClosePort()
        {
            try
            {
                if (_port.IsOpen)
                {
                    _port.Close();
                }
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Failed to close MOZA serial port {Port}", Device.PortName);
            }

            // A disconnected port must be initialized from scratch on reconnect:
            // the wheel's live colour buffer is volatile.
            _lastRpmLedFrame = null;
            _lastRpmActiveMask = 0;
            _lastButtonLedFrame = null;
            _lastButtonActiveMask = 0;
            _ledsInitialized = false;
            _previousTelemetryMode = null;
            _lastRpmColorSignature = null;
            _lastButtonColorSignature = null;

            SetStatus(DeviceConnectionStatus.Disconnected);
        }

        private void SetStatus(DeviceConnectionStatus status)
        {
            if (_status == status)
            {
                return;
            }

            _status = status;
            Device.Status = status;
            _statusChanged(Device.Id);
        }
    }
}
