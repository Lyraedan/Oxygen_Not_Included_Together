#if DEBUG
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ONI_Together.DebugTools
{
    /// <summary>
    /// Always-on lightweight allocation/GC sampler for the GC / Alloc devtool tab.
    /// </summary>
    internal sealed class AllocationMonitor : MonoBehaviour
    {
        public const int HistorySize = 300;
        private const float SampleInterval = 0.5f;
        private const int MaxGcEvents = 32;

        public struct GcEvent
        {
            public float Time;
            public int Generation;
            public float HeapBeforeGB;
            public float HeapAfterGB;
            public float FrameMs;
            public long AllocatedBytes;
        }

        private static AllocationMonitor Instance;

        private static readonly float[] AllocRateHistory = new float[HistorySize];
        private static readonly float[] HeapHistory = new float[HistorySize];
        private static readonly float[] GcHistory = new float[HistorySize];
        private static readonly GcEvent[] GcEvents = new GcEvent[MaxGcEvents];
        private static int _historyIndex;
        private static int _historyCount;
        private static int _gcEventIndex;
        private static int _gcEventCount;

        private static long _lastAllocatedBytes;
        private static long _totalAllocatedBytes;
        private static float _elapsedSinceReset;
        private static long _excludedAllocatedBytes;
        private static long _sampleAccumAllocated;
        private static float _sampleAccumTime;
        private static int _sampleAccumFrames;

        private static float _allocationRateMBs;
        private static long _lastFrameAllocationBytes;
        private static float _fps;
        private static float _lastFrameMs;
        private static float _managedHeapMB;
        private static float _monoUsedMB;
        private static float _monoHeapMB;
        private static float _reservedMB;
        private static float _tempAllocatorMB;

        private static int _lastGen0;
        private static int _lastGen1;
        private static int _lastGen2;
        private static int _sampleGcEvents;
        private static long _lastHeapBytes;
        private static float _lastGcTime = -999f;
        private static int _lastGcGen;
        private static float _lastGcFrameMs;
        private static bool _paused;

        public static bool Paused
        {
            get => _paused;
            set
            {
                _paused = value;
                if (_paused)
                {
                    _lastAllocatedBytes = GC.GetAllocatedBytesForCurrentThread();
                    _sampleAccumAllocated = 0;
                    _sampleAccumTime = 0f;
                    _sampleAccumFrames = 0;
                }
            }
        }

        public static float AllocationRateMBs => _allocationRateMBs;
        public static long LastFrameAllocationBytes => _lastFrameAllocationBytes;
        public static float Fps => _fps;
        public static float LastFrameMs => _lastFrameMs;
        public static float ManagedHeapMB => _managedHeapMB;
        public static float MonoUsedMB => _monoUsedMB;
        public static float MonoHeapMB => _monoHeapMB;
        public static float ReservedMB => _reservedMB;
        public static float TempAllocatorMB => _tempAllocatorMB;
        public static long TotalAllocatedSinceResetBytes => _totalAllocatedBytes;
        public static float ElapsedSinceReset => _elapsedSinceReset;
        public static int Gen0Collections => _lastGen0;
        public static int Gen1Collections => _lastGen1;
        public static int Gen2Collections => _lastGen2;
        public static int GcEventCount => _gcEventCount;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            ResetStats();
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        private void Update()
        {
            if (_paused)
                return;

            long currentAllocated = GC.GetAllocatedBytesForCurrentThread();
            long allocatedDelta = currentAllocated - _lastAllocatedBytes;
            _lastAllocatedBytes = currentAllocated;

            long excluded = _excludedAllocatedBytes;
            _excludedAllocatedBytes = 0;
            if (excluded > 0)
                allocatedDelta = Math.Max(0, allocatedDelta - excluded);
            if (allocatedDelta > 0)
                _totalAllocatedBytes += allocatedDelta;
            _lastFrameAllocationBytes = allocatedDelta;

            float dt = Time.unscaledDeltaTime;
            _elapsedSinceReset += dt > 0f ? dt : 0f;
            _lastFrameMs = dt > 0f ? dt * 1000f : 0f;

            int gen0 = GC.CollectionCount(0);
            int gen1 = GC.CollectionCount(1);
            int gen2 = GC.CollectionCount(2);
            if (gen0 != _lastGen0 || gen1 != _lastGen1 || gen2 != _lastGen2)
            {
                int generation = gen2 != _lastGen2 ? 2 : gen1 != _lastGen1 ? 1 : 0;
                long heapBytes = GC.GetTotalMemory(false);
                RecordGcEvent(generation, heapBytes, allocatedDelta);
                _lastGen0 = gen0;
                _lastGen1 = gen1;
                _lastGen2 = gen2;
            }

            _sampleAccumAllocated += allocatedDelta;
            _sampleAccumTime += dt;
            _sampleAccumFrames++;
            if (_sampleAccumTime >= SampleInterval)
            {
                Sample(gen0, gen1, gen2);
            }
        }

        private static void Sample(int gen0, int gen1, int gen2)
        {
            float time = _sampleAccumTime;
            if (time > 0f)
            {
                _allocationRateMBs = (float)(_sampleAccumAllocated / (1024.0 * 1024.0) / time);
                _fps = _sampleAccumFrames / time;
            }

            long heapBytes = GC.GetTotalMemory(false);
            _managedHeapMB = (float)(heapBytes / (1024.0 * 1024.0));
            try
            {
                _monoUsedMB = (float)(UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / (1024.0 * 1024.0));
                _monoHeapMB = (float)(UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong() / (1024.0 * 1024.0));
                _reservedMB = (float)(UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong() / (1024.0 * 1024.0));
                _tempAllocatorMB = (float)(UnityEngine.Profiling.Profiler.GetTempAllocatorSize() / (1024.0 * 1024.0));
            }
            catch
            {
            }
            _lastHeapBytes = heapBytes;

            AllocRateHistory[_historyIndex] = _allocationRateMBs;
            HeapHistory[_historyIndex] = _managedHeapMB;
            GcHistory[_historyIndex] = _sampleGcEvents;
            _sampleGcEvents = 0;
            _lastGen0 = gen0;
            _lastGen1 = gen1;
            _lastGen2 = gen2;
            _historyIndex = (_historyIndex + 1) % HistorySize;
            if (_historyCount < HistorySize)
                _historyCount++;

            _sampleAccumAllocated = 0;
            _sampleAccumTime = 0f;
            _sampleAccumFrames = 0;
        }

        private static void RecordGcEvent(int generation, long heapAfterBytes, long allocatedDelta)
        {
            _lastGcTime = Time.unscaledTime;
            _lastGcGen = generation;
            _lastGcFrameMs = _lastFrameMs;
            _sampleGcEvents++;
            GcEvents[_gcEventIndex] = new GcEvent
            {
                Time = Time.unscaledTime,
                Generation = generation,
                HeapBeforeGB = (float)(_lastHeapBytes / (1024.0 * 1024.0 * 1024.0)),
                HeapAfterGB = (float)(heapAfterBytes / (1024.0 * 1024.0 * 1024.0)),
                FrameMs = _lastFrameMs,
                AllocatedBytes = allocatedDelta,
            };
            _gcEventIndex = (_gcEventIndex + 1) % MaxGcEvents;
            if (_gcEventCount < MaxGcEvents)
                _gcEventCount++;
        }

        public static void ExcludeAllocations(long bytes)
        {
            if (bytes > 0)
                _excludedAllocatedBytes += bytes;
        }

        public static void ResetStats()
        {
            _lastAllocatedBytes = GC.GetAllocatedBytesForCurrentThread();
            _totalAllocatedBytes = 0;
            _elapsedSinceReset = 0f;
            _excludedAllocatedBytes = 0;
            _sampleAccumAllocated = 0;
            _sampleAccumTime = 0f;
            _sampleAccumFrames = 0;
            _allocationRateMBs = 0f;
            _lastFrameAllocationBytes = 0;
            _fps = 0f;
            _lastFrameMs = 0f;
            _historyIndex = 0;
            _historyCount = 0;
            _gcEventIndex = 0;
            _gcEventCount = 0;
            _sampleGcEvents = 0;
            Array.Clear(AllocRateHistory, 0, HistorySize);
            Array.Clear(HeapHistory, 0, HistorySize);
            Array.Clear(GcHistory, 0, HistorySize);
            _lastGen0 = GC.CollectionCount(0);
            _lastGen1 = GC.CollectionCount(1);
            _lastGen2 = GC.CollectionCount(2);
            _lastHeapBytes = GC.GetTotalMemory(false);
            _managedHeapMB = (float)(_lastHeapBytes / (1024.0 * 1024.0));
            _lastGcTime = -999f;
        }

        public static void GetHistory(out float[] allocRate, out float[] heap, out float[] gc)
        {
            allocRate = Ordered(AllocRateHistory);
            heap = Ordered(HeapHistory);
            gc = Ordered(GcHistory);
        }

        private static float[] Ordered(float[] ring)
        {
            float[] result = new float[_historyCount];
            if (_historyCount < HistorySize)
            {
                Array.Copy(ring, 0, result, 0, _historyCount);
            }
            else
            {
                int tail = HistorySize - _historyIndex;
                Array.Copy(ring, _historyIndex, result, 0, tail);
                Array.Copy(ring, 0, result, tail, _historyIndex);
            }
            return result;
        }

        public static int CopyGcEvents(List<GcEvent> result)
        {
            result.Clear();
            for (int i = 0; i < _gcEventCount; i++)
            {
                int index = (_gcEventIndex - 1 - i + MaxGcEvents * 2) % MaxGcEvents;
                result.Add(GcEvents[index]);
            }
            return result.Count;
        }

        public static float TimeSinceLastGc => _lastGcTime < 0f ? -1f : Time.unscaledTime - _lastGcTime;
        public static int LastGcGeneration => _lastGcGen;
        public static float LastGcFrameMs => _lastGcFrameMs;
    }
}
#endif
