using IL2KoreaUdpPlugin;

static class Program
{
    private static int _checks;

    public static void Main()
    {
        ConstantInputSettlesAtZero();
        DerivativesUseSourceTickTime();
        DiscontinuitiesClearDerivedValues();
        VibrationEnvelopeIsRateIndependent();
        TelemetryPacketParsesEngineStateAndGunfire();
        TelemetryPacketRejectsMalformedLengths();
        Console.WriteLine($"Telemetry signal tests passed ({_checks} checks). ");
    }

    private static void ConstantInputSettlesAtZero()
    {
        var processor = new TelemetrySignalProcessor();
        for (uint tick = 1; tick <= 200; tick++)
            processor.Update(tick, 2.25f, 0.0f, -0.32f, 0.01f, 0.0f, 0.0f);

        Near(processor.JerkX, 0.0f, 0.0001f, "constant acceleration jerk");
        Near(processor.AccVibrationRms, 0.0f, 0.0001f, "constant acceleration vibration");
        Near(processor.AngularVibrationRms, 0.0f, 0.0001f, "constant angular vibration");
    }

    private static void DerivativesUseSourceTickTime()
    {
        var everyTick = new TelemetrySignalProcessor();
        everyTick.Update(10, 0, 0, 0, 0, 0, 0);
        bool valid = everyTick.Update(11, 1, -2, 0.5f, 0.1f, 0, 0);
        True(valid, "one-tick derivative valid");
        Near(everyTick.SampleIntervalMs, 20, 0.001f, "one-tick interval");
        Near(everyTick.JerkX, 50, 0.001f, "one-tick jerk X");
        Near(everyTick.JerkY, -100, 0.001f, "one-tick jerk Y");
        Near(everyTick.AngularAccelX, 5, 0.001f, "one-tick angular acceleration");

        var decimated = new TelemetrySignalProcessor();
        decimated.Update(20, 0, 0, 0, 0, 0, 0);
        valid = decimated.Update(22, 1, 0, 0, 0, 0, 0);
        True(valid, "two-tick derivative valid");
        Near(decimated.SampleIntervalMs, 40, 0.001f, "two-tick interval");
        True(decimated.SourceTickDelta == 2, "two-tick source delta");
        Near(decimated.JerkX, 25, 0.001f, "two-tick jerk X");
    }

    private static void DiscontinuitiesClearDerivedValues()
    {
        var processor = new TelemetrySignalProcessor();
        processor.Update(1, 0, 0, 0, 0, 0, 0);
        processor.Update(2, 2, 0, 0, 0, 0, 0);
        True(processor.JerkX > 0, "precondition jerk exists");

        bool valid = processor.Update(20, 10, 0, 0, 0, 0, 0);
        True(!valid, "large tick gap rejected");
        Near(processor.JerkX, 0, 0.0001f, "gap clears jerk");
        True(processor.SourceTickDelta == 0, "gap clears source delta");
        Near(processor.AccVibrationRms, 0, 0.0001f, "gap clears vibration envelope");
    }

    private static void VibrationEnvelopeIsRateIndependent()
    {
        float rms50 = RunSine(decimation: 1);
        float rms25 = RunSine(decimation: 2);
        True(rms50 > 0.2f, "50 Hz sine produces vibration");
        True(rms25 > 0.2f, "25 Hz sine produces vibration");
        // A 5 Hz signal has only five samples per cycle at 25 Hz, so some
        // discrete-filter attenuation is expected. It should remain the same
        // order of magnitude rather than doubling with tick decimation.
        Near(rms25, rms50, rms50 * 0.35f, "RMS remains stable across decimation");
    }

    private static float RunSine(uint decimation)
    {
        var processor = new TelemetrySignalProcessor();
        for (uint tick = 0; tick <= 500; tick += decimation)
        {
            float time = tick / TelemetrySignalProcessor.PhysicsHz;
            float acceleration = (float)Math.Sin(2.0 * Math.PI * 5.0 * time);
            processor.Update(tick, 0, 0, acceleration, 0, 0, 0);
        }

        return processor.AccVibrationRms;
    }

    private static void TelemetryPacketParsesEngineStateAndGunfire()
    {
        byte[] packet = BuildTelemetryPacket(
            (0, new[] { 2400.0f, 0.0f }),
            (2, new[] { 38.0f, 0.0f }),
            (3, new[] { 0.4f, 0.0f }));
        bool valid = TelemetryPacketParser.TryParse(packet, out var sample);
        True(valid, "documented telemetry packet parses");
        True(sample.Tick == 1234, "telemetry tick");
        True(sample.EngineCount == 2, "engine count");
        Near(sample.EngineRpmAverage, 1200, 0.001f, "average engine RPM");
        Near(sample.EngineRpmMax, 2400, 0.001f, "maximum engine RPM");
        Near(sample.EngineShakeFrequency, 38, 0.001f, "maximum active engine shake frequency");
        Near(sample.EngineShakeAmplitude, 0.4f, 0.001f, "combined engine shake amplitude");
        True(sample.GunFire, "gunfire event");
    }

    private static void TelemetryPacketRejectsMalformedLengths()
    {
        byte[] packet = BuildTelemetryPacket((0, new[] { 1000.0f }));
        packet[4]--;
        True(!TelemetryPacketParser.TryParse(packet, out _), "declared size mismatch rejected");
        packet = BuildTelemetryPacket((0, new[] { float.NaN }));
        True(!TelemetryPacketParser.TryParse(packet, out _), "non-finite engine value rejected");
        packet = BuildTelemetryPacket((0, new[] { -100.0f }));
        True(!TelemetryPacketParser.TryParse(packet, out _), "negative engine RPM rejected");
        packet = BuildTelemetryPacket((3, new[] { 1.01f }));
        True(!TelemetryPacketParser.TryParse(packet, out _), "out-of-range shake amplitude rejected");
    }

    private static byte[] BuildTelemetryPacket(params (ushort Id, float[] Values)[] indicators)
    {
        int size = 11 + indicators.Sum(item => 3 + item.Values.Length * sizeof(float)) + 1 + 4;
        var packet = new byte[size];
        Array.Copy(BitConverter.GetBytes(TelemetryPacketParser.PacketId), 0, packet, 0, 4);
        Array.Copy(BitConverter.GetBytes((ushort)size), 0, packet, 4, 2);
        Array.Copy(BitConverter.GetBytes((uint)1234), 0, packet, 6, 4);
        packet[10] = (byte)indicators.Length;
        int offset = 11;
        foreach (var indicator in indicators)
        {
            Array.Copy(BitConverter.GetBytes(indicator.Id), 0, packet, offset, 2);
            packet[offset + 2] = (byte)indicator.Values.Length;
            offset += 3;
            foreach (float value in indicator.Values)
            {
                Array.Copy(BitConverter.GetBytes(value), 0, packet, offset, sizeof(float));
                offset += sizeof(float);
            }
        }
        packet[offset++] = 1;
        Array.Copy(BitConverter.GetBytes((ushort)9), 0, packet, offset, 2);
        packet[offset + 2] = 1;
        packet[offset + 3] = 0;
        return packet;
    }

    private static void Near(float actual, float expected, float tolerance, string name)
    {
        _checks++;
        if (Math.Abs(actual - expected) > tolerance)
            throw new InvalidOperationException($"{name}: expected {expected} ± {tolerance}, got {actual}");
    }

    private static void True(bool condition, string name)
    {
        _checks++;
        if (!condition)
            throw new InvalidOperationException(name);
    }
}
