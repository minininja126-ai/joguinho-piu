using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    public struct TelemetrySnapshot
    {
        public float avgFps;
        public float onePercentLowFps;
        public float medianFrameMs;
        public int relativeStutters;
        public int sampleCount;
        public float mousePollingHz;
        public int activePollingSamples;
    }

    /// <summary>
    /// Pure-C# rolling hardware telemetry tracker (Pacote 3B):
    /// - Rolling frame-time ring (240 frames) for Avg FPS, 1% Low FPS, Median frame ms,
    ///   and relative stutter detection (dt > 2.5x median AND dt > 12 ms).
    /// - Real hardware mouse polling rate (ev/s) computed from median active inter-packet interval
    ///   (immune to idle pauses > 25 ms and single USB coalescing outliers).
    /// </summary>
    public sealed class HardwareTelemetryTracker
    {
        public const int FrameWindowCapacity = 240;
        public const int PollingIntervalCapacity = 256;
        public const float StutterMedianMultiplier = 2.5f;
        public const float StutterFloorSec = 0.012f;

        private readonly float[] _frameDts = new float[FrameWindowCapacity];
        private int _frameWrite;
        private int _frameCount;

        private readonly float[] _pollIntervals = new float[PollingIntervalCapacity];
        private int _pollWrite;
        private int _pollCount;
        private double _lastPacketTimeSec = -1.0;

        public void Reset()
        {
            _frameWrite = 0;
            _frameCount = 0;
            _pollWrite = 0;
            _pollCount = 0;
            _lastPacketTimeSec = -1.0;
        }

        public void RecordFrameDt(float dtSec)
        {
            if (float.IsNaN(dtSec) || float.IsInfinity(dtSec) || dtSec <= 0.0001f || dtSec > 1.0f)
                return;
            _frameDts[_frameWrite] = dtSec;
            _frameWrite = (_frameWrite + 1) % FrameWindowCapacity;
            if (_frameCount < FrameWindowCapacity) _frameCount++;
        }

        public void RecordMousePacketTime(double timestampSec)
        {
            if (double.IsNaN(timestampSec) || double.IsInfinity(timestampSec)) return;
            if (_lastPacketTimeSec >= 0.0)
            {
                double dt = timestampSec - _lastPacketTimeSec;
                // Keep active hardware polling intervals (40 Hz .. 20 kHz), ignoring idle gaps > 25 ms
                if (dt >= 0.00005 && dt <= 0.025)
                {
                    _pollIntervals[_pollWrite] = (float)dt;
                    _pollWrite = (_pollWrite + 1) % PollingIntervalCapacity;
                    if (_pollCount < PollingIntervalCapacity) _pollCount++;
                }
            }
            _lastPacketTimeSec = timestampSec;
        }

        public TelemetrySnapshot GetSnapshot()
        {
            var snap = new TelemetrySnapshot { sampleCount = _frameCount, activePollingSamples = _pollCount };

            if (_frameCount > 0)
            {
                var sorted = new List<float>(_frameCount);
                double sum = 0.0;
                for (int i = 0; i < _frameCount; i++)
                {
                    float dt = _frameDts[i];
                    sorted.Add(dt);
                    sum += dt;
                }
                sorted.Sort();

                double meanDt = sum / _frameCount;
                snap.avgFps = meanDt > 1e-6 ? (float)(1.0 / meanDt) : 0f;

                int mid = _frameCount / 2;
                float medDt = (_frameCount % 2 == 1) ? sorted[mid] : 0.5f * (sorted[mid - 1] + sorted[mid]);
                snap.medianFrameMs = medDt * 1000f;

                // 1% Low FPS: mean of the worst 1% (at least 1) slowest frames in the rolling window
                int worstCount = Math.Max(1, (int)Math.Ceiling(_frameCount * 0.01));
                double worstSum = 0.0;
                for (int i = _frameCount - worstCount; i < _frameCount; i++)
                    worstSum += sorted[i];
                double meanWorstDt = worstSum / worstCount;
                snap.onePercentLowFps = meanWorstDt > 1e-6 ? (float)(1.0 / meanWorstDt) : 0f;

                // Relative stutters: > 2.5x median AND > 12 ms
                float stutterThresh = Math.Max(StutterFloorSec, medDt * StutterMedianMultiplier);
                int stutters = 0;
                for (int i = _frameCount - 1; i >= 0; i--)
                {
                    if (sorted[i] > stutterThresh) stutters++;
                    else break;
                }
                snap.relativeStutters = stutters;
            }

            if (_pollCount >= 8)
            {
                var pList = new List<float>(_pollCount);
                for (int i = 0; i < _pollCount; i++) pList.Add(_pollIntervals[i]);
                float medInterval = DspSignal.Median(pList, 0f);
                if (medInterval >= 0.00005f)
                    snap.mousePollingHz = 1.0f / medInterval;
            }

            return snap;
        }
    }
}
