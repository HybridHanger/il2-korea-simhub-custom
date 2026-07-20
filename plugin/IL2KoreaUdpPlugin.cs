// =============================================================================
// IL-2: Korea Custom UDP Plugin for SimHub
// =============================================================================
//
// PURPOSE:
// Standalone SimHub plugin that listens for raw binary UDP telemetry from
// IL-2: Korea on port 24321, parses the 44-byte motion/telemetry packets,
// validates the packet header, and exposes all fields as SimHub properties
// under the "IL2Korea." namespace.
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
//  32      4    float   Acc_X      Surge acceleration (m/s²)
//  36      4    float   Acc_Y      Sway acceleration (m/s²)
//  40      4    float   Acc_Z      Heave acceleration (m/s²)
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
    /// Parses raw binary motion device packets and exposes them as SimHub properties.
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
        /// Minimum valid packet size in bytes.
        /// Header (8) + Orientation (12) + Spin (12) + Acceleration (12) = 44.
        /// </summary>
        private const int MIN_PACKET_SIZE = 44;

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
        private volatile float _accZ = 9.81f; // Default to 1G gravity so haptics don't trigger when idle

        /// <summary>Tracks whether we are actively receiving valid packets.</summary>
        private volatile bool _isReceiving;

        private volatile float _prevAccX;
        private uint _prevTick;
        private bool _hasPreviousPacket;
        private volatile float _jerkX;
        private long _gunFireEndTicks;
        private volatile bool _gunFired_Inferred;

        private volatile int _packetsPerSecond;
        private int _packetsInWindow;
        private long _packetWindowStartTicks;

        /// <summary>Timestamp of the last valid packet for timeout detection.</summary>
        private long _lastPacketTicks;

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

            // Linear acceleration (m/s²)
            pluginManager.AddProperty("IL2Korea.AccX", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.AccY", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.AccZ", this.GetType(), 0.0f);

            // Status properties
            pluginManager.AddProperty("IL2Korea.IsReceiving", this.GetType(), false);
            pluginManager.AddProperty("IL2Korea.GunFired_Inferred", this.GetType(), false);
            pluginManager.AddProperty("IL2Korea.JerkX", this.GetType(), 0.0f);
            pluginManager.AddProperty("IL2Korea.PacketsPerSecond", this.GetType(), 0);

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
            bool receiving = _isReceiving && (now - lastPacket) < TimeSpan.TicksPerSecond * 2;
            _isReceiving = receiving;

            if (!receiving)
            {
                _yaw = 0; _pitch = 0; _roll = 0;
                _spinX = 0; _spinY = 0; _spinZ = 0;
                _accX = 0; _accY = 0;
                _accZ = 9.81f; // Rest at 1G so gravity-subtracting formulas produce 0
                _jerkX = 0;
                _gunFired_Inferred = false;
                _packetsPerSecond = 0;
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
            pluginManager.SetPropertyValue("IL2Korea.GunFired_Inferred", this.GetType(), _gunFired_Inferred);
            pluginManager.SetPropertyValue("IL2Korea.JerkX", this.GetType(), _jerkX);
            pluginManager.SetPropertyValue("IL2Korea.PacketsPerSecond", this.GetType(), _packetsPerSecond);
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

                    if (data == null || data.Length < MIN_PACKET_SIZE)
                    {
                        // Packet too small - skip
                        continue;
                    }

                    // Parse and validate the packet
                    ParsePacket(data);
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
                return;
            }

            // -----------------------------------------------------------------
            // PARSE ALL FIELDS
            // BitConverter uses the system's native endianness, which on
            // Windows (x86/x64) is Little-Endian - matching the game's output.
            // -----------------------------------------------------------------

            // Packet header
            _packetId = packetId;
            uint tick = BitConverter.ToUInt32(data, 4);
            _tick = tick;

            // Orientation (Euler angles in radians)
            _yaw   = BitConverter.ToSingle(data, 8);
            _pitch = BitConverter.ToSingle(data, 12);
            _roll  = BitConverter.ToSingle(data, 16);

            // Angular velocity (radians per second)
            _spinX = BitConverter.ToSingle(data, 20);
            _spinY = BitConverter.ToSingle(data, 24);
            _spinZ = BitConverter.ToSingle(data, 28);

            // Linear acceleration (meters per second squared)
            float newAccX = BitConverter.ToSingle(data, 32);  // Surge (forward/back)
            _accY = BitConverter.ToSingle(data, 36);  // Sway  (left/right)
            _accZ = BitConverter.ToSingle(data, 40);  // Heave (up/down)

            // Infer gunfire from massive negative spikes in AccX (Jerk).
            // Use the source tick rate rather than UDP arrival time so network jitter
            // does not alter the calculated derivative.
            long nowTicks = DateTime.UtcNow.Ticks;
            if (_hasPreviousPacket)
            {
                uint tickDelta = tick - _prevTick; // UInt32 subtraction handles tick wraparound.
                if (tickDelta > 0 && tickDelta <= 5)
                {
                    const float physicsHz = 50.0f;
                    _jerkX = (newAccX - _prevAccX) * physicsHz / tickDelta;
                    if (_jerkX < -1000.0f)
                    {
                        _gunFired_Inferred = true;
                        Interlocked.Exchange(ref _gunFireEndTicks, nowTicks + TimeSpan.TicksPerMillisecond * 100);
                    }
                }
                else
                {
                    // A discontinuity has no meaningful derivative and must not retain
                    // the previous gunfire state.
                    _jerkX = 0;
                }
            }

            if (nowTicks >= Interlocked.Read(ref _gunFireEndTicks))
                _gunFired_Inferred = false;

            _prevAccX = newAccX;
            _prevTick = tick;
            _hasPreviousPacket = true;
            _accX = newAccX;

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
    }
}
