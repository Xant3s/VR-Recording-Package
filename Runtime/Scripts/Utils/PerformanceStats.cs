using System;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using VRRecorder.AudioRecording;
using VRRecorder.Binary;
using VRRecorder.Core;
using VRRecorder.VoiceoverMode;

namespace VRRecorder.Utils {
    /// <summary>
    /// Runtime performance monitor for VR recording/replay.
    /// Samples frame times, memory, pool stats, and writer/reader queue depths.
    /// Writes a CSV log to Application.persistentDataPath for offline analysis.
    /// Attach to any GameObject in the scene to enable.
    /// </summary>
    public class PerformanceStats : MonoBehaviour {
        [Header("Sampling")]
        [Tooltip("How often (in seconds) to write a row to the CSV log.")]
        [SerializeField] private float sampleIntervalSeconds = 1f;

        [Tooltip("How many recent frames to include in rolling min/max/avg.")]
        [SerializeField] private int rollingWindowSize = 300;

        [Header("Lag Detection")]
        [Tooltip("Frame time threshold in ms. Frames above this are logged as spikes.")]
        [SerializeField] private float lagSpikeThresholdMs = 14f;

        [Header("References (auto-found if null)")]
        [SerializeField] private RecordManager recordManager;
        [SerializeField] private ReplayManager replayManager;

        // --- Rolling frame time tracking ---
        private float[] frameTimes;
        private int frameTimeIndex;
        private int frameTimeCount;
        private int lagSpikeCount;
        private float worstFrameTimeMs;

        // --- Memory baseline ---
        private long baselineMemoryBytes;
        private bool baselineCaptured;

        // --- CSV ---
        private StreamWriter csvWriter;
        private float nextSampleTime;
        private string csvPath;

        // --- Profiler recorders (read VRRec markers programmatically) ---
        private ProfilerRecorder recordFrameRecorder;
        private ProfilerRecorder replayFrameRecorder;
        private ProfilerRecorder flushBatchRecorder;
        private ProfilerRecorder loadChunkRecorder;
        private ProfilerRecorder audioEncodeRecorder;
        private ProfilerRecorder audioDecodeRecorder;
        private ProfilerRecorder windowUpdateRecorder;
        private ProfilerRecorder writeChunkRecorder;

        private void Awake() {
            frameTimes = new float[rollingWindowSize];
            if(recordManager == null) recordManager = FindObjectOfType<RecordManager>();
            if(replayManager == null) replayManager = FindObjectOfType<ReplayManager>();
        }

        private void OnEnable() {
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
            var deviceName = SystemInfo.deviceName.Replace(" ", "_");
            var directory = FileUtils.GetPerfLogPath();
            FileUtils.EnsureDirectoryExists(directory);
            csvPath = Path.Combine(directory, $"perf_{deviceName}_{timestamp}.csv");
            csvWriter = new StreamWriter(csvPath, false, Encoding.UTF8);
            csvWriter.WriteLine(
                "Time,State," +
                "FrameTime_Avg_ms,FrameTime_Min_ms,FrameTime_Max_ms," +
                "LagSpikes,WorstSpike_ms," +
                "Memory_MB,MemoryDelta_MB," +
                "RecordFrame_Main_us,ReplayFrame_Main_us,FlushBatch_Main_us,LoadChunk_Worker_us,AudioEncode_Worker_us,AudioDecode_Worker_us,WriteChunk_Worker_us,AudioUnderruns,WindowUpdate_Main_us," +
                "WriteQueueDepth,LoadQueueDepth," +
                "BuilderPoolMisses,BatchPoolMisses,AudioPoolMisses"
            );
            csvWriter.Flush();

            nextSampleTime = Time.unscaledTime + sampleIntervalSeconds;
            lagSpikeCount = 0;
            worstFrameTimeMs = 0;

            recordFrameRecorder = ProfilerRecorder.StartNew(RecordManager.RecordFrameMarker);
            replayFrameRecorder = ProfilerRecorder.StartNew(ReplayManager.ReplayFrameMarker);
            flushBatchRecorder = ProfilerRecorder.StartNew(StreamingRecordingWriter.FlushBatchMarker);
            loadChunkRecorder = ProfilerRecorder.StartNew(StreamingRecordingReader.LoadChunkMarker);
            audioEncodeRecorder = ProfilerRecorder.StartNew(StreamingAudioEncoder.AudioEncodeMarker);
            audioDecodeRecorder = ProfilerRecorder.StartNew(AudioDecoder.DecodeAheadMarker);
            windowUpdateRecorder = ProfilerRecorder.StartNew(StreamingRecordingReader.WindowUpdateMarker);
            writeChunkRecorder = ProfilerRecorder.StartNew(StreamingRecordingWriter.WriteChunkMarker);

            Debug.Log($"[PerformanceStats] Logging to: {csvPath}");
        }

        private void OnDisable() {
            recordFrameRecorder.Dispose();
            replayFrameRecorder.Dispose();
            flushBatchRecorder.Dispose();
            loadChunkRecorder.Dispose();
            audioEncodeRecorder.Dispose();
            audioDecodeRecorder.Dispose();
            windowUpdateRecorder.Dispose();
            writeChunkRecorder.Dispose();

            csvWriter?.Flush();
            csvWriter?.Dispose();
            csvWriter = null;

            Debug.Log($"[PerformanceStats] CSV saved to: {csvPath}");
        }

        private void Update() {
            var dt = Time.unscaledDeltaTime;
            var dtMs = dt * 1000f;

            // Rolling frame time buffer
            frameTimes[frameTimeIndex] = dtMs;
            frameTimeIndex = (frameTimeIndex + 1) % rollingWindowSize;
            if(frameTimeCount < rollingWindowSize) frameTimeCount++;

            // Lag spike detection
            if(dtMs > lagSpikeThresholdMs) {
                lagSpikeCount++;
                if(dtMs > worstFrameTimeMs) worstFrameTimeMs = dtMs;
            }

            // Capture baseline on first sample
            if(!baselineCaptured) {
                baselineMemoryBytes = GC.GetTotalMemory(false);
                baselineCaptured = true;
            }

            // Periodic CSV sample
            if(Time.unscaledTime >= nextSampleTime) {
                WriteSample();
                nextSampleTime = Time.unscaledTime + sampleIntervalSeconds;
            }
        }

        private void WriteSample() {
            if(csvWriter == null) return;

            ComputeRollingStats(out var avg, out var min, out var max);

            var currentMemory = GC.GetTotalMemory(false);
            var memoryMb = currentMemory / (1024.0 * 1024.0);
            var memoryDeltaMb = (currentMemory - baselineMemoryBytes) / (1024.0 * 1024.0);

            var state = GlobalStateMachine.Instance != null
                ? GlobalStateMachine.Instance.State.ToString()
                : "Unknown";

            // Writer stats
            var writeQueueDepth = 0;
            var builderPoolMisses = 0;
            var writer = recordManager != null ? recordManager.ActiveWriter : null;
            if(writer != null) {
                writeQueueDepth = writer.WriteQueueDepth;
                builderPoolMisses = writer.BuilderPoolMisses;
            }

            // Reader stats
            var loadQueueDepth = 0;
            var batchPoolMisses = 0;
            var audioPoolMisses = 0;
            var reader = replayManager != null ? replayManager.Reader : null;
            if(reader != null) {
                loadQueueDepth = reader.LoadQueueDepth;
                batchPoolMisses = reader.BatchPoolMisses;
                audioPoolMisses = reader.AudioPoolMisses;
            }

            // Audio underrun stats
            var underrunCount = 0;
            if(replayManager != null) {
                var audioReplays = replayManager.GetComponentsInChildren<AudioReplay>();
                foreach(var ar in audioReplays) underrunCount += ar.UnderrunCount;
                var voiceoverReplays = replayManager.GetComponentsInChildren<VoiceoverReplay>();
                foreach(var cr in voiceoverReplays) underrunCount += cr.UnderrunCount;
            }

            // Profiler recorder values (nanoseconds → microseconds)
            var recordUs = GetLastValueUs(recordFrameRecorder);
            var replayUs = GetLastValueUs(replayFrameRecorder);
            var flushUs = GetLastValueUs(flushBatchRecorder);
            var loadChunkUs = GetLastValueUs(loadChunkRecorder);
            var audioEncUs = GetLastValueUs(audioEncodeRecorder);
            var audioDecUs = GetLastValueUs(audioDecodeRecorder);
            var writeUs = GetLastValueUs(writeChunkRecorder);
            var windowUs = GetLastValueUs(windowUpdateRecorder);

            var ci = CultureInfo.InvariantCulture;
            csvWriter.WriteLine(string.Format(ci,
                "{0:F2},{1},{2:F2},{3:F2},{4:F2},{5},{6:F2},{7:F2},{8:F2},{9:F1},{10:F1},{11:F1},{12:F1},{13:F1},{14:F1},{15:F1},{16},{17:F1},{18},{19},{20},{21},{22}",
                Time.unscaledTime, state,
                avg, min, max,
                lagSpikeCount, worstFrameTimeMs,
                memoryMb, memoryDeltaMb,
                recordUs, replayUs, flushUs, loadChunkUs, audioEncUs, audioDecUs, writeUs, underrunCount, windowUs,
                writeQueueDepth, loadQueueDepth,
                builderPoolMisses, batchPoolMisses, audioPoolMisses
            ));
            csvWriter.Flush();

            // Reset per-interval counters
            lagSpikeCount = 0;
            worstFrameTimeMs = 0;
        }

        private void ComputeRollingStats(out float avg, out float min, out float max) {
            avg = 0;
            min = float.MaxValue;
            max = 0;

            for(var i = 0; i < frameTimeCount; i++) {
                var t = frameTimes[i];
                avg += t;
                if(t < min) min = t;
                if(t > max) max = t;
            }

            if(frameTimeCount > 0) avg /= frameTimeCount;
            else min = 0;
        }

        private static float GetLastValueUs(ProfilerRecorder recorder) {
            if(!recorder.Valid || recorder.Count == 0) return 0;
            return recorder.LastValue / 1000f; // ns → µs
        }
    }
}
