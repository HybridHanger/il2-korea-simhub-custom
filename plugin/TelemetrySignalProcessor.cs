using System;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("TelemetrySignalProcessor.Tests")]

namespace IL2KoreaUdpPlugin
{
    /// <summary>
    /// Calculates source-tick derivatives and rate-independent vibration
    /// features without assuming that any acceleration axis contains gravity.
    /// </summary>
    internal sealed class TelemetrySignalProcessor
    {
        internal const float PhysicsHz = 50.0f;
        private const float DynamicBaselineCutoffHz = 0.75f;
        private const float VibrationBaselineCutoffHz = 5.0f;
        private const float RmsTimeConstantSeconds = 0.15f;
        private const uint MaximumDerivativeTickGap = 5;

        private bool _hasPreviousSample;
        private uint _previousTick;
        private float _previousAccX;
        private float _previousAccY;
        private float _previousAccZ;
        private float _previousSpinX;
        private float _previousSpinY;
        private float _previousSpinZ;
        private float _accBaselineX;
        private float _accBaselineY;
        private float _accBaselineZ;
        private float _spinBaselineX;
        private float _spinBaselineY;
        private float _spinBaselineZ;
        private float _vibrationAccBaselineX;
        private float _vibrationAccBaselineY;
        private float _vibrationAccBaselineZ;
        private float _vibrationSpinBaselineX;
        private float _vibrationSpinBaselineY;
        private float _vibrationSpinBaselineZ;
        private float _accRmsSquared;
        private float _angularRmsSquared;

        internal float JerkX { get; private set; }
        internal float JerkY { get; private set; }
        internal float JerkZ { get; private set; }
        internal float AngularAccelX { get; private set; }
        internal float AngularAccelY { get; private set; }
        internal float AngularAccelZ { get; private set; }
        internal float DynamicAccX { get; private set; }
        internal float DynamicAccY { get; private set; }
        internal float DynamicAccZ { get; private set; }
        internal float DynamicSpinX { get; private set; }
        internal float DynamicSpinY { get; private set; }
        internal float DynamicSpinZ { get; private set; }
        internal float AccVibrationRms { get; private set; }
        internal float AngularVibrationRms { get; private set; }
        internal float SampleIntervalMs { get; private set; }
        internal uint SourceTickDelta { get; private set; }

        /// <summary>
        /// Updates all derived features. Returns false for the first sample or
        /// a source-tick discontinuity, when a derivative is not meaningful.
        /// </summary>
        internal bool Update(
            uint tick,
            float accX,
            float accY,
            float accZ,
            float spinX,
            float spinY,
            float spinZ)
        {
            if (!_hasPreviousSample)
            {
                Initialize(tick, accX, accY, accZ, spinX, spinY, spinZ);
                return false;
            }

            uint tickDelta = tick - _previousTick;
            if (tickDelta == 0 || tickDelta > MaximumDerivativeTickGap)
            {
                Initialize(tick, accX, accY, accZ, spinX, spinY, spinZ);
                return false;
            }

            float dt = tickDelta / PhysicsHz;
            SourceTickDelta = tickDelta;
            SampleIntervalMs = dt * 1000.0f;

            JerkX = (accX - _previousAccX) / dt;
            JerkY = (accY - _previousAccY) / dt;
            JerkZ = (accZ - _previousAccZ) / dt;
            AngularAccelX = (spinX - _previousSpinX) / dt;
            AngularAccelY = (spinY - _previousSpinY) / dt;
            AngularAccelZ = (spinZ - _previousSpinZ) / dt;

            float baselineAlpha = 1.0f - (float)Math.Exp(-2.0 * Math.PI * DynamicBaselineCutoffHz * dt);
            _accBaselineX += baselineAlpha * (accX - _accBaselineX);
            _accBaselineY += baselineAlpha * (accY - _accBaselineY);
            _accBaselineZ += baselineAlpha * (accZ - _accBaselineZ);
            _spinBaselineX += baselineAlpha * (spinX - _spinBaselineX);
            _spinBaselineY += baselineAlpha * (spinY - _spinBaselineY);
            _spinBaselineZ += baselineAlpha * (spinZ - _spinBaselineZ);

            DynamicAccX = accX - _accBaselineX;
            DynamicAccY = accY - _accBaselineY;
            DynamicAccZ = accZ - _accBaselineZ;
            DynamicSpinX = spinX - _spinBaselineX;
            DynamicSpinY = spinY - _spinBaselineY;
            DynamicSpinZ = spinZ - _spinBaselineZ;

            float vibrationAlpha = 1.0f - (float)Math.Exp(-2.0 * Math.PI * VibrationBaselineCutoffHz * dt);
            _vibrationAccBaselineX += vibrationAlpha * (accX - _vibrationAccBaselineX);
            _vibrationAccBaselineY += vibrationAlpha * (accY - _vibrationAccBaselineY);
            _vibrationAccBaselineZ += vibrationAlpha * (accZ - _vibrationAccBaselineZ);
            _vibrationSpinBaselineX += vibrationAlpha * (spinX - _vibrationSpinBaselineX);
            _vibrationSpinBaselineY += vibrationAlpha * (spinY - _vibrationSpinBaselineY);
            _vibrationSpinBaselineZ += vibrationAlpha * (spinZ - _vibrationSpinBaselineZ);

            float vibrationAccX = accX - _vibrationAccBaselineX;
            float vibrationAccY = accY - _vibrationAccBaselineY;
            float vibrationAccZ = accZ - _vibrationAccBaselineZ;
            float vibrationSpinX = spinX - _vibrationSpinBaselineX;
            float vibrationSpinY = spinY - _vibrationSpinBaselineY;
            float vibrationSpinZ = spinZ - _vibrationSpinBaselineZ;
            float accEnergy = vibrationAccX * vibrationAccX
                + vibrationAccY * vibrationAccY
                + vibrationAccZ * vibrationAccZ;
            float angularEnergy = vibrationSpinX * vibrationSpinX
                + vibrationSpinY * vibrationSpinY
                + vibrationSpinZ * vibrationSpinZ;

            float rmsAlpha = 1.0f - (float)Math.Exp(-dt / RmsTimeConstantSeconds);
            _accRmsSquared += rmsAlpha * (accEnergy - _accRmsSquared);
            _angularRmsSquared += rmsAlpha * (angularEnergy - _angularRmsSquared);
            AccVibrationRms = (float)Math.Sqrt(Math.Max(0.0f, _accRmsSquared));
            AngularVibrationRms = (float)Math.Sqrt(Math.Max(0.0f, _angularRmsSquared));

            StorePrevious(tick, accX, accY, accZ, spinX, spinY, spinZ);
            return true;
        }

        internal void Reset()
        {
            _hasPreviousSample = false;
            _previousTick = 0;
            _accRmsSquared = 0;
            _angularRmsSquared = 0;
            ClearOutputs();
        }

        private void Initialize(
            uint tick,
            float accX,
            float accY,
            float accZ,
            float spinX,
            float spinY,
            float spinZ)
        {
            _accBaselineX = accX;
            _accBaselineY = accY;
            _accBaselineZ = accZ;
            _spinBaselineX = spinX;
            _spinBaselineY = spinY;
            _spinBaselineZ = spinZ;
            _vibrationAccBaselineX = accX;
            _vibrationAccBaselineY = accY;
            _vibrationAccBaselineZ = accZ;
            _vibrationSpinBaselineX = spinX;
            _vibrationSpinBaselineY = spinY;
            _vibrationSpinBaselineZ = spinZ;
            _accRmsSquared = 0;
            _angularRmsSquared = 0;
            ClearOutputs();
            StorePrevious(tick, accX, accY, accZ, spinX, spinY, spinZ);
            _hasPreviousSample = true;
        }

        private void StorePrevious(
            uint tick,
            float accX,
            float accY,
            float accZ,
            float spinX,
            float spinY,
            float spinZ)
        {
            _previousTick = tick;
            _previousAccX = accX;
            _previousAccY = accY;
            _previousAccZ = accZ;
            _previousSpinX = spinX;
            _previousSpinY = spinY;
            _previousSpinZ = spinZ;
        }

        private void ClearOutputs()
        {
            JerkX = 0;
            JerkY = 0;
            JerkZ = 0;
            AngularAccelX = 0;
            AngularAccelY = 0;
            AngularAccelZ = 0;
            DynamicAccX = 0;
            DynamicAccY = 0;
            DynamicAccZ = 0;
            DynamicSpinX = 0;
            DynamicSpinY = 0;
            DynamicSpinZ = 0;
            AccVibrationRms = 0;
            AngularVibrationRms = 0;
            SampleIntervalMs = 0;
            SourceTickDelta = 0;
        }
    }
}
