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
