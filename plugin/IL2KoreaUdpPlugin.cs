// =============================================================================
// IL-2: Korea Custom UDP Plugin for SimHub
// =============================================================================
//
// PURPOSE:
// Standalone SimHub plugin that listens for raw binary UDP telemetry from
// IL-2: Korea on port 24321, parses the fixed-size motion packets and the
// documented variable-size telemetry packets, and exposes their fields as
// SimHub properties under the "IL2Korea." namespace.
//
// This plugin bypasses the legacy "IL-2 Sturmovik" game plugin which has a
// known 60-second parser buffer delay caused by Great Battles profile
// incompatibilities.
//
// INSTALLATION:
// 1. Build this project targeting .NET Framework 4.8
// 2. Copy the output DLL to your SimHub installation directory
// 3. Restart SimHub - the plugin will appear in the plugin list
//
// PACKET FORMAT (44 bytes, Little-Endian):
// Offset  Size  Type    Name       Description
// ------  ----  ------  ---------  ------------------------------------
//   0      4    UInt32  Packet_ID  Header magic (expected 0x494C0100)
//   4      4    UInt32  Tick       Frame counter (1 = 1/50 sec)
//   8      4    float   Yaw        Heading in radians
//  12      4    float   Pitch      Pitch in radians
//  16      4    float   Roll       Bank angle in radians
//  20      4    float   Spin_X     Roll rate (rad/s)
//  24      4    float   Spin_Y     Pitch rate (rad/s)
//  28      4    float   Spin_Z     Yaw rate (rad/s)
//  32      4    float   Acc_X      Reported surge component (units under calibration)
//  36      4    float   Acc_Y      Reported sway component (units under calibration)
//  40      4    float   Acc_Z      Reported heave component (units under calibration)
// =============================================================================

using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Runtime.CompilerServices;
using GameReaderCommon;
using SimHub.Plugins;

namespace IL2KoreaUdpPlugin
{
    /// <summary>
    /// SimHub plugin that reads IL-2: Korea telemetry via a custom UDP listener.
    /// Parses motiondevice and telemetrydevice packets and exposes them as SimHub properties.
    /// </summary>
    [PluginDescription("Custom UDP telemetry reader for IL-2: Korea. Bypasses the legacy IL-2 Sturmovik plugin to eliminate the 60-second parser buffer delay.")]
    [PluginAuthor("IL2-SimHub-Hack")]
    [PluginName("IL-2: Korea Custom UDP")]
    public class IL2KoreaPlugin : IPlugin, IDataPlugin
    {
        // =====================================================================
        // Constants
        // =====================================================================

        /// <summary>
        /// Expected packet header magic number: 0x494C0100 ("IL" + v1.0).
        /// Packets with a different header are silently discarded.
        /// </summary>
        private const uint EXPECTED_PACKET_ID = 0x494C0100;

        /// <summary>
        /// Exact motion packet size in bytes.
        /// Header (8) + Orientation (12) + Spin (12) + Acceleration (12) = 44.
        /// </summary>
        private const int MOTION_PACKET_SIZE = 44;

        /// <summary>
        /// Experimental fallback threshold derived from the recorded gunfire
        /// capture. Trigger-gated detection remains the preferred method.
        /// </summary>
        private const float GUN_RECOIL_JERK_THRESHOLD = -150.0f;

        /// <summary>
        /// UDP port to listen on. Must match the port configured in
        /// IL-2: Korea's data/startup.cfg [KEY = motiondevice] section.
        /// </summary>
        private const int UDP_PORT = 24321;

        // =====================================================================
        // Plugin Properties (exposed to SimHub)
        // =====================================================================

        /// <summary>Gets the SimHub PluginManager instance.</summary>
        public PluginManager PluginManager { get; set; }

        // --- Parsed telemetry values (volatile for thread-safe reads) ---
        private volatile uint _packetId;
        private volatile uint _tick;
        private volatile float _yaw;
        private volatile float _pitch;
        private volatile float _roll;
        private volatile float _spinX;
        private volatile float _spinY;
        private volatile float _spinZ;
        private volatile float _accX;
        private volatile float _accY;
        private volatile float _accZ;

        /// <summary>Tracks whether we are actively receiving valid packets.</summary>
        private volatile bool _isReceiving;

        private volatile float _jerkX;
        private volatile float _jerkY;
        private volatile float _jerkZ;
        private volatile float _angularAccelX;
        private volatile float _angularAccelY;
        private volatile float _angularAccelZ;
        private volatile float _dynamicAccX;
        private volatile float _dynamicAccY;
        private volatile float _dynamicAccZ;
        private volatile float _dynamicSpinX;
        private volatile float _dynamicSpinY;
        private volatile float _dynamicSpinZ;
        private volatile float _accVibrationRms;
        private volatile float _angularVibrationRms;
        private volatile float _sampleIntervalMs;
        private volatile uint _telemetryTick;
        private volatile int _engineCount;
        private volatile float _engineRpmAverage;
        private volatile float _engineRpmMax;
        private volatile float _engineShakeFrequency;
        private volatile float _engineShakeAmplitude;
        private volatile bool _isTelemetryReceiving;
        private long _gunFireEndTicks;
        private volatile bool _gunFired_Inferred;
        private readonly TelemetrySignalProcessor _signalProcessor = new TelemetrySignalProcessor();
        private readonly object _signalLock = new object();

        private volatile int _packetsPerSecond;
        private int _packetsInWindow;
        private long _packetWindowStartTicks;
        private volatile int _ignoredDatagrams;
        private volatile int _invalidMotionPackets;
        private volatile int _lastDatagramSize;
        private volatile int _droppedSourceFrames;
        private volatile int _invalidTelemetryPackets;
        private volatile int _gunFireEvents;

        /// <summary>Timestamp of the last valid packet for timeout detection.</summary>
        private long _lastPacketTicks;
        private long _lastTelemetryPacketTicks;

        // =====================================================================
        // UDP Listener Infrastructure
        // =====================================================================

        private UdpClient _udpClient;
        private Thread _listenerThread;
        private volatile bool _isRunning;
        private readonly object _lock = new object();

        // =====================================================================
        // IPlugin Implementation
        // =====================================================================

        /// <summary>
        /// Called by SimHub when the plugin is first loaded.
        /// Registers all telemetry properties and starts the UDP listener.
        /// </summary>
        /// <param name="pluginManager">The SimHub plugin manager instance.</param>
        public void Init(PluginManager pluginManager)
        {
            PluginManager = pluginManager;

            // -----------------------------------------------------------------
            // Register SimHub properties under the "IL2Korea." namespace.
            // These will appear in SimHub's Property Explorer and can be used
            // in bindings, JavaScript formulas, ShakeIt profiles, etc.
            // -----------------------------------------------------------------

            // Packet header
            pluginManager.AddProperty("IL2Korea.PacketID", this.GetType(), 0u);
            pluginManager.AddProperty("IL2Korea.Tick", this.GetType(), 0u);

            // Orientation (Euler angles in radians)
            pluginManager.AddProperty("IL2Korea.Yaw", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.Pitch", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.Roll", this.GetType(), 0.0f);

            // Angular velocity (radians/sec)
            pluginManager.AddProperty("IL2Korea.SpinX", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.SpinY", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.SpinZ", this.GetType(), 0.0f);

            // Reported acceleration components. Preserve the raw game values;
            // their units and gravity convention are still being calibrated.
            pluginManager.AddProperty("IL2Korea.AccX", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.AccY", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.AccZ", this.GetType(), 0.0f);

            // Status properties
            pluginManager.AddProperty("IL2Korea.IsReceiving", this.GetType(), false);
            pluginManager.AddProperty("IL2Korea.GunFired", this.GetType(), false);
            pluginManager.AddProperty("IL2Korea.GunFired_Inferred", this.GetType(), false);
            pluginManager.AddProperty("IL2Korea.JerkX", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.JerkY", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.JerkZ", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.AngularAccelX", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.AngularAccelY", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.AngularAccelZ", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.DynamicAccX", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.DynamicAccY", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.DynamicAccZ", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.DynamicSpinX", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.DynamicSpinY", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.DynamicSpinZ", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.AccVibrationRms", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.AngularVibrationRms", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.SampleIntervalMs", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.TelemetryTick", this.GetType(), 0u);
            pluginManager.AddProperty("IL2Korea.IsTelemetryReceiving", this.GetType(), false);
            pluginManager.AddProperty("IL2Korea.EngineCount", this.GetType(), 0);
            pluginManager.AddProperty("IL2Korea.EngineRpmAverage", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.EngineRpmMax", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.EngineShakeFrequency", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.EngineShakeAmplitude", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.PacketsPerSecond", this.GetType(), 0);
            pluginManager.AddProperty("IL2Korea.IgnoredDatagrams", this.GetType(), 0);
            pluginManager.AddProperty("IL2Korea.InvalidMotionPackets", this.GetType(), 0);
            pluginManager.AddProperty("IL2Korea.LastDatagramSize", this.GetType(), 0);
            pluginManager.AddProperty("IL2Korea.DroppedSourceFrames", this.GetType(), 0);
            pluginManager.AddProperty("IL2Korea.InvalidTelemetryPackets", this.GetType(), 0);
            pluginManager.AddProperty("IL2Korea.GunFireEvents", this.GetType(), 0);

            // Start the background UDP listener
            StartListener();

            SimHub.Logging.Current.Info("[IL2Korea] Plugin initialized. Listening on UDP port " + UDP_PORT);
        }

        /// <summary>
        /// Called by SimHub when the plugin is being unloaded.
        /// Stops the UDP listener and releases all resources.
        /// </summary>
        /// <param name="pluginManager">The SimHub plugin manager instance.</param>
        public void End(PluginManager pluginManager)
        {
            StopListener();
            SimHub.Logging.Current.Info("[IL2Korea] Plugin shutdown complete.");
        }

        // =====================================================================
        // IDataPlugin Implementation
        // =====================================================================

        /// <summary>
        /// Called by SimHub on every data update cycle (up to 60Hz).
        /// Pushes the latest parsed telemetry values to the registered properties.
        /// </summary>
        /// <param name="pluginManager">The SimHub plugin manager instance.</param>
        /// <param name="data">Current game data context (unused - we read from UDP).</param>
        public void DataUpdate(PluginManager pluginManager, ref GameData data)
        {
            // Check for receive timeout (2 seconds without valid packets)
            long now = DateTime.UtcNow.Ticks;
            long lastPacket = Interlocked.Read(ref _lastPacketTicks);
            bool wasReceiving = _isReceiving;
            bool receiving = wasReceiving && (now - lastPacket) < TimeSpan.TicksPerSecond * 2;
            _isReceiving = receiving;
            long lastTelemetryPacket = Interlocked.Read(ref _lastTelemetryPacketTicks);
            bool telemetryReceiving = _isTelemetryReceiving
                && (now - lastTelemetryPacket) < TimeSpan.TicksPerSecond * 2;
            _isTelemetryReceiving = telemetryReceiving;

            if (!receiving)
            {
                _yaw = 0; _pitch = 0; _roll = 0;
                _spinX = 0; _spinY = 0; _spinZ = 0;
                _accX = 0; _accY = 0; _accZ = 0;
                _jerkX = 0; _jerkY = 0; _jerkZ = 0;
                _angularAccelX = 0; _angularAccelY = 0; _angularAccelZ = 0;
                _dynamicAccX = 0; _dynamicAccY = 0; _dynamicAccZ = 0;
                _dynamicSpinX = 0; _dynamicSpinY = 0; _dynamicSpinZ = 0;
                _accVibrationRms = 0; _angularVibrationRms = 0;
                _sampleIntervalMs = 0;
                _gunFired_Inferred = false;
                _packetsPerSecond = 0;

                if (wasReceiving)
                {
                    lock (_signalLock)
                    {
                        _signalProcessor.Reset();
                    }
                }
            }

            if (!telemetryReceiving)
            {
                _telemetryTick = 0;
                _engineCount = 0;
                _engineRpmAverage = 0;
                _engineRpmMax = 0;
                _engineShakeFrequency = 0;
                _engineShakeAmplitude = 0;
            }

            // Push telemetry values to SimHub properties
            pluginManager.SetPropertyValue("IL2Korea.PacketID", this.GetType(), _packetId);
            pluginManager.SetPropertyValue("IL2Korea.Tick", this.GetType(), _tick);

            pluginManager.SetPropertyValue("IL2Korea.Yaw", this.GetType(), _yaw);
            pluginManager.SetPropertyValue("IL2Korea.Pitch", this.GetType(), _pitch);
            pluginManager.SetPropertyValue("IL2Korea.Roll", this.GetType(), _roll);

            pluginManager.SetPropertyValue("IL2Korea.SpinX", this.GetType(), _spinX);
            pluginManager.SetPropertyValue("IL2Korea.SpinY", this.GetType(), _spinY);
            pluginManager.SetPropertyValue("IL2Korea.SpinZ", this.GetType(), _spinZ);

            pluginManager.SetPropertyValue("IL2Korea.AccX", this.GetType(), _accX);
            pluginManager.SetPropertyValue("IL2Korea.AccY", this.GetType(), _accY);
            pluginManager.SetPropertyValue("IL2Korea.AccZ", this.GetType(), _accZ);

            pluginManager.SetPropertyValue("IL2Korea.IsReceiving", this.GetType(), receiving);
            pluginManager.SetPropertyValue("IL2Korea.GunFired", this.GetType(), _gunFired_Inferred);
            pluginManager.SetPropertyValue("IL2Korea.GunFired_Inferred", this.GetType(), _gunFired_Inferred);
            pluginManager.SetPropertyValue("IL2Korea.JerkX", this.GetType(), _jerkX);
            pluginManager.SetPropertyValue("IL2Korea.JerkY", this.GetType(), _jerkY);
            pluginManager.SetPropertyValue("IL2Korea.JerkZ", this.GetType(), _jerkZ);
            pluginManager.SetPropertyValue("IL2Korea.AngularAccelX", this.GetType(), _angularAccelX);
            pluginManager.SetPropertyValue("IL2Korea.AngularAccelY", this.GetType(), _angularAccelY);
            pluginManager.SetPropertyValue("IL2Korea.AngularAccelZ", this.GetType(), _angularAccelZ);
            pluginManager.SetPropertyValue("IL2Korea.DynamicAccX", this.GetType(), _dynamicAccX);
            pluginManager.SetPropertyValue("IL2Korea.DynamicAccY", this.GetType(), _dynamicAccY);
            pluginManager.SetPropertyValue("IL2Korea.DynamicAccZ", this.GetType(), _dynamicAccZ);
            pluginManager.SetPropertyValue("IL2Korea.DynamicSpinX", this.GetType(), _dynamicSpinX);
            pluginManager.SetPropertyValue("IL2Korea.DynamicSpinY", this.GetType(), _dynamicSpinY);
            pluginManager.SetPropertyValue("IL2Korea.DynamicSpinZ", this.GetType(), _dynamicSpinZ);
            pluginManager.SetPropertyValue("IL2Korea.AccVibrationRms", this.GetType(), _accVibrationRms);
            pluginManager.SetPropertyValue("IL2Korea.AngularVibrationRms", this.GetType(), _angularVibrationRms);
            pluginManager.SetPropertyValue("IL2Korea.SampleIntervalMs", this.GetType(), _sampleIntervalMs);
            pluginManager.SetPropertyValue("IL2Korea.TelemetryTick", this.GetType(), _telemetryTick);
            pluginManager.SetPropertyValue("IL2Korea.IsTelemetryReceiving", this.GetType(), telemetryReceiving);
            pluginManager.SetPropertyValue("IL2Korea.EngineCount", this.GetType(), _engineCount);
            pluginManager.SetPropertyValue("IL2Korea.EngineRpmAverage", this.GetType(), _engineRpmAverage);
            pluginManager.SetPropertyValue("IL2Korea.EngineRpmMax", this.GetType(), _engineRpmMax);
            pluginManager.SetPropertyValue("IL2Korea.EngineShakeFrequency", this.GetType(), _engineShakeFrequency);
            pluginManager.SetPropertyValue("IL2Korea.EngineShakeAmplitude", this.GetType(), _engineShakeAmplitude);
            pluginManager.SetPropertyValue("IL2Korea.PacketsPerSecond", this.GetType(), _packetsPerSecond);
            pluginManager.SetPropertyValue("IL2Korea.IgnoredDatagrams", this.GetType(), _ignoredDatagrams);
            pluginManager.SetPropertyValue("IL2Korea.InvalidMotionPackets", this.GetType(), _invalidMotionPackets);
            pluginManager.SetPropertyValue("IL2Korea.LastDatagramSize", this.GetType(), _lastDatagramSize);
            pluginManager.SetPropertyValue("IL2Korea.DroppedSourceFrames", this.GetType(), _droppedSourceFrames);
            pluginManager.SetPropertyValue("IL2Korea.InvalidTelemetryPackets", this.GetType(), _invalidTelemetryPackets);
            pluginManager.SetPropertyValue("IL2Korea.GunFireEvents", this.GetType(), _gunFireEvents);
        }

        // =====================================================================
        // UDP Listener
        // =====================================================================

        /// <summary>
        /// Starts the background UDP listener thread.
        /// </summary>
        private void StartListener()
        {
            lock (_lock)
            {
                if (_isRunning) return;

                try
                {
                    _udpClient = new UdpClient(UDP_PORT);
                    _udpClient.Client.ReceiveTimeout = 1000; // 1 second timeout for clean shutdown
                    _isRunning = true;

                    _listenerThread = new Thread(ListenerLoop)
                    {
                        Name = "IL2Korea_UDP_Listener",
                        IsBackground = true,
                        Priority = ThreadPriority.AboveNormal
                    };
                    _listenerThread.Start();

                    SimHub.Logging.Current.Info("[IL2Korea] UDP listener started on port " + UDP_PORT);
                }
                catch (SocketException ex)
                {
                    SimHub.Logging.Current.Error("[IL2Korea] Failed to bind UDP port " + UDP_PORT + ": " + ex.Message);
                    SimHub.Logging.Current.Error("[IL2Korea] Is another application already using this port?");
                    _isRunning = false;
                    _udpClient?.Close();
                    _udpClient = null;
                }
            }
        }

        /// <summary>
        /// Stops the background UDP listener thread and releases the socket.
        /// </summary>
        private void StopListener()
        {
            lock (_lock)
            {
                _isRunning = false;

                // Close the UDP client to unblock any pending Receive() call
                try
                {
                    _udpClient?.Close();
                }
                catch (Exception) { /* Swallow close errors during shutdown */ }

                // Wait for the listener thread to exit (max 3 seconds)
                if (_listenerThread != null && _listenerThread.IsAlive)
                {
                    _listenerThread.Join(3000);
                }

                _udpClient = null;
                _listenerThread = null;
                _isReceiving = false;

                SimHub.Logging.Current.Info("[IL2Korea] UDP listener stopped.");
            }
        }

        /// <summary>
        /// Main loop for the background UDP listener thread.
        /// Continuously receives datagrams and parses them into telemetry fields.
        /// </summary>
        private void ListenerLoop()
        {
            IPEndPoint remoteEndPoint = new IPEndPoint(IPAddress.Any, 0);

            while (_isRunning)
            {
                try
                {
                    // Block until a datagram arrives (or timeout)
                    byte[] data = _udpClient.Receive(ref remoteEndPoint);

                    if (data == null)
                    {
                        continue;
                    }

                    _lastDatagramSize = data.Length;
                    if (data.Length < sizeof(uint))
                    {
                        _ignoredDatagrams++;
                        continue;
                    }

                    uint packetId = BitConverter.ToUInt32(data, 0);
                    if (packetId == EXPECTED_PACKET_ID)
                    {
                        if (data.Length == MOTION_PACKET_SIZE)
                            ParsePacket(data);
                        else
                            _invalidMotionPackets++;
                    }
                    else if (packetId == TelemetryPacketParser.PacketId)
                    {
                        ParseTelemetryPacket(data);
                    }
                    else
                    {
                        _ignoredDatagrams++;
                    }
                }
                catch (SocketException ex)
                {
                    // Timeout is expected - just loop back
                    if (ex.SocketErrorCode == SocketError.TimedOut)
                        continue;

                    // Socket was closed (shutdown) - exit the loop
                    if (!_isRunning)
                        break;

                    SimHub.Logging.Current.Warn("[IL2Korea] Socket error: " + ex.Message);
                }
                catch (ObjectDisposedException)
                {
                    // UdpClient was disposed during shutdown - exit cleanly
                    break;
                }
                catch (Exception ex)
                {
                    if (!_isRunning) break;
                    SimHub.Logging.Current.Error("[IL2Korea] Unexpected error in listener: " + ex.Message);

                    // Brief sleep to prevent tight error loops
                    Thread.Sleep(100);
                }
            }
        }

        /// <summary>
        /// Parses a raw UDP datagram into telemetry fields.
        /// Validates the packet header before extracting data.
        /// All multi-byte values are read as Little-Endian (native x86/x64 order).
        /// </summary>
        /// <param name="data">Raw byte array from the UDP datagram.</param>
        private void ParsePacket(byte[] data)
        {
            // -----------------------------------------------------------------
            // HEADER VALIDATION
            // Read the 4-byte magic number and verify it matches the expected
            // IL-2 telemetry packet identifier.
            // -----------------------------------------------------------------
            uint packetId = BitConverter.ToUInt32(data, 0);

            if (packetId != EXPECTED_PACKET_ID)
            {
                // Not an IL-2 telemetry packet - silently discard.
                // This prevents parsing garbage data from other applications
                // that may be broadcasting on the same port.
                _invalidMotionPackets++;
                return;
            }

            // -----------------------------------------------------------------
            // PARSE ALL FIELDS
            // BitConverter uses the system's native endianness, which on
            // Windows (x86/x64) is Little-Endian - matching the game's output.
            // -----------------------------------------------------------------

            uint tick = BitConverter.ToUInt32(data, 4);
            float yaw = BitConverter.ToSingle(data, 8);
            float pitch = BitConverter.ToSingle(data, 12);
            float roll = BitConverter.ToSingle(data, 16);
            float spinX = BitConverter.ToSingle(data, 20);
            float spinY = BitConverter.ToSingle(data, 24);
            float spinZ = BitConverter.ToSingle(data, 28);
            float accX = BitConverter.ToSingle(data, 32);
            float accY = BitConverter.ToSingle(data, 36);
            float accZ = BitConverter.ToSingle(data, 40);

            if (!IsFinite(yaw) || !IsFinite(pitch) || !IsFinite(roll)
                || !IsFinite(spinX) || !IsFinite(spinY) || !IsFinite(spinZ)
                || !IsFinite(accX) || !IsFinite(accY) || !IsFinite(accZ))
            {
                _invalidMotionPackets++;
                return;
            }

            // Store raw values only after the entire packet has passed
            // validation. Individual fields are volatile for cross-thread reads.
            _packetId = packetId;
            _tick = tick;
            _yaw = yaw;
            _pitch = pitch;
            _roll = roll;
            _spinX = spinX;
            _spinY = spinY;
            _spinZ = spinZ;
            _accX = accX;
            _accY = accY;
            _accZ = accZ;

            // Calculate derivatives and vibration envelopes from the 50 Hz
            // source tick, not UDP arrival time or SimHub's display refresh.
            long nowTicks = DateTime.UtcNow.Ticks;
            bool derivativeValid;
            lock (_signalLock)
            {
                derivativeValid = _signalProcessor.Update(tick, accX, accY, accZ, spinX, spinY, spinZ);
                _jerkX = _signalProcessor.JerkX;
                _jerkY = _signalProcessor.JerkY;
                _jerkZ = _signalProcessor.JerkZ;
                _angularAccelX = _signalProcessor.AngularAccelX;
                _angularAccelY = _signalProcessor.AngularAccelY;
                _angularAccelZ = _signalProcessor.AngularAccelZ;
                _dynamicAccX = _signalProcessor.DynamicAccX;
                _dynamicAccY = _signalProcessor.DynamicAccY;
                _dynamicAccZ = _signalProcessor.DynamicAccZ;
                _dynamicSpinX = _signalProcessor.DynamicSpinX;
                _dynamicSpinY = _signalProcessor.DynamicSpinY;
                _dynamicSpinZ = _signalProcessor.DynamicSpinZ;
                _accVibrationRms = _signalProcessor.AccVibrationRms;
                _angularVibrationRms = _signalProcessor.AngularVibrationRms;
                _sampleIntervalMs = _signalProcessor.SampleIntervalMs;
                if (derivativeValid && _signalProcessor.SourceTickDelta > 1)
                    _droppedSourceFrames += (int)_signalProcessor.SourceTickDelta - 1;
            }

            if (derivativeValid && _jerkX < GUN_RECOIL_JERK_THRESHOLD)
            {
                _gunFired_Inferred = true;
                Interlocked.Exchange(ref _gunFireEndTicks, nowTicks + TimeSpan.TicksPerMillisecond * 80);
            }
            if (nowTicks >= Interlocked.Read(ref _gunFireEndTicks))
                _gunFired_Inferred = false;

            // Publish a one-second rolling receive rate for diagnostics.
            if (_packetWindowStartTicks == 0)
                _packetWindowStartTicks = nowTicks;
            _packetsInWindow++;
            long windowElapsed = nowTicks - _packetWindowStartTicks;
            if (windowElapsed >= TimeSpan.TicksPerSecond)
            {
                _packetsPerSecond = (int)(_packetsInWindow * (double)TimeSpan.TicksPerSecond / windowElapsed);
                _packetsInWindow = 0;
                _packetWindowStartTicks = nowTicks;
            }

            // Mark as actively receiving
            _isReceiving = true;
            Interlocked.Exchange(ref _lastPacketTicks, nowTicks);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private void ParseTelemetryPacket(byte[] data)
        {
            if (!TelemetryPacketParser.TryParse(data, out TelemetryPacketParser.Sample sample))
            {
                _invalidTelemetryPackets++;
                return;
            }

            _telemetryTick = sample.Tick;
            _engineCount = sample.EngineCount;
            _engineRpmAverage = sample.HasEngineRpm ? sample.EngineRpmAverage : 0;
            _engineRpmMax = sample.HasEngineRpm ? sample.EngineRpmMax : 0;
            _engineShakeFrequency = sample.HasEngineShakeFrequency
                ? sample.EngineShakeFrequency
                : 0;
            _engineShakeAmplitude = sample.HasEngineShakeAmplitude
                ? sample.EngineShakeAmplitude
                : 0;

            long nowTicks = DateTime.UtcNow.Ticks;
            if (sample.GunFire)
            {
                _gunFireEvents++;
                _gunFired_Inferred = true;
                Interlocked.Exchange(
                    ref _gunFireEndTicks,
                    nowTicks + TimeSpan.TicksPerMillisecond * 80);
            }
            _isTelemetryReceiving = true;
            Interlocked.Exchange(ref _lastTelemetryPacketTicks, nowTicks);
        }
    }
}
