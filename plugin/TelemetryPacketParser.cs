using System;

namespace IL2KoreaUdpPlugin
{
    /// <summary>
    /// Parses the documented IL-2 telemetrydevice packet (revision 1.2).
    /// </summary>
    internal static class TelemetryPacketParser
    {
        internal const uint PacketId = 0x54000101;
        private const ushort EngineRpmIndicator = 0;
        private const ushort EngineShakeFrequencyIndicator = 2;
        private const ushort EngineShakeAmplitudeIndicator = 3;
        private const ushort GunFireEvent = 9;
        private const int HeaderSize = 11;

        internal sealed class Sample
        {
            internal uint Tick { get; set; }
            internal bool HasEngineRpm { get; set; }
            internal int EngineCount { get; set; }
            internal float EngineRpmAverage { get; set; }
            internal float EngineRpmMax { get; set; }
            internal bool HasEngineShakeFrequency { get; set; }
            internal float EngineShakeFrequency { get; set; }
            internal bool HasEngineShakeAmplitude { get; set; }
            internal float EngineShakeAmplitude { get; set; }
            internal bool GunFire { get; set; }
        }

        internal static bool TryParse(byte[] data, out Sample sample)
        {
            sample = new Sample();
            if (data == null || data.Length < HeaderSize + 1)
                return false;
            if (BitConverter.ToUInt32(data, 0) != PacketId)
                return false;

            ushort declaredSize = BitConverter.ToUInt16(data, 4);
            if (declaredSize != data.Length)
                return false;

            var parsed = new Sample { Tick = BitConverter.ToUInt32(data, 6) };
            int offset = HeaderSize;
            int indicatorCount = data[10];
            for (int index = 0; index < indicatorCount; index++)
            {
                if (offset + 3 > data.Length)
                    return false;
                ushort indicatorId = BitConverter.ToUInt16(data, offset);
                int valueCount = data[offset + 2];
                offset += 3;
                int valuesSize = valueCount * sizeof(float);
                if (offset + valuesSize > data.Length)
                    return false;

                if (indicatorId == EngineRpmIndicator)
                {
                    if (!ReadAverageAndMaximum(data, offset, valueCount, out float average, out float maximum))
                        return false;
                    parsed.HasEngineRpm = valueCount > 0;
                    parsed.EngineCount = Math.Max(parsed.EngineCount, valueCount);
                    parsed.EngineRpmAverage = average;
                    parsed.EngineRpmMax = maximum;
                }
                else if (indicatorId == EngineShakeFrequencyIndicator)
                {
                    if (!ReadMaximum(data, offset, valueCount, false, out float frequency))
                        return false;
                    parsed.HasEngineShakeFrequency = valueCount > 0;
                    parsed.EngineCount = Math.Max(parsed.EngineCount, valueCount);
                    parsed.EngineShakeFrequency = frequency;
                }
                else if (indicatorId == EngineShakeAmplitudeIndicator)
                {
                    if (!ReadRootSumSquare(data, offset, valueCount, out float amplitude))
                        return false;
                    parsed.HasEngineShakeAmplitude = valueCount > 0;
                    parsed.EngineCount = Math.Max(parsed.EngineCount, valueCount);
                    parsed.EngineShakeAmplitude = amplitude;
                }
                offset += valuesSize;
            }

            if (offset + 1 > data.Length)
                return false;
            int eventCount = data[offset++];
            for (int index = 0; index < eventCount; index++)
            {
                if (offset + 3 > data.Length)
                    return false;
                ushort eventId = BitConverter.ToUInt16(data, offset);
                int eventSize = data[offset + 2];
                offset += 3;
                if (offset + eventSize > data.Length)
                    return false;
                if (eventId == GunFireEvent)
                    parsed.GunFire = true;
                offset += eventSize;
            }

            if (offset != data.Length)
                return false;
            sample = parsed;
            return true;
        }

        private static bool ReadAverageAndMaximum(
            byte[] data,
            int offset,
            int count,
            out float average,
            out float maximum)
        {
            average = 0;
            maximum = 0;
            if (count == 0)
                return true;
            double sum = 0;
            for (int index = 0; index < count; index++)
            {
                float value = BitConverter.ToSingle(data, offset + index * sizeof(float));
                if (!IsFinite(value) || value < 0)
                    return false;
                sum += value;
                maximum = Math.Max(maximum, value);
            }
            average = (float)(sum / count);
            return true;
        }

        private static bool ReadMaximum(
            byte[] data,
            int offset,
            int count,
            bool normalized,
            out float result)
        {
            result = 0;
            for (int index = 0; index < count; index++)
            {
                float value = BitConverter.ToSingle(data, offset + index * sizeof(float));
                if (!IsFinite(value) || value < 0 || (normalized && value > 1))
                    return false;
                result = Math.Max(result, value);
            }
            return true;
        }

        private static bool ReadRootSumSquare(
            byte[] data,
            int offset,
            int count,
            out float result)
        {
            result = 0;
            double energy = 0;
            for (int index = 0; index < count; index++)
            {
                float value = BitConverter.ToSingle(data, offset + index * sizeof(float));
                if (!IsFinite(value) || value < 0 || value > 1)
                    return false;
                energy += value * value;
            }
            result = (float)Math.Min(Math.Sqrt(energy), 1.0);
            return true;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
