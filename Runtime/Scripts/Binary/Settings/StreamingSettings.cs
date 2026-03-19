using UnityEngine;

namespace VRRecorder.Binary {
    [CreateAssetMenu(fileName = "StreamingSettings", menuName = "VRRecorder/Settings/StreamingSettings")]
    public class StreamingSettings : ScriptableObject {
        private static StreamingSettings instance;

        public static StreamingSettings Instance {
            get {
                if(instance == null) {
                    instance = Resources.Load<StreamingSettings>("StreamingSettings");
                    if(instance == null) {
                        instance = CreateInstance<StreamingSettings>();
                    }
                }

                return instance;
            }
        }

        [Header("Writer Settings")]
        [Tooltip("Target size for each binary chunk in bytes. Balances I/O throughput vs memory usage.")]
        public int targetChunkSize = 128 * 1024; // 128KB

        [Tooltip("Maximum number of frames per batch. Affects frequency of I/O operations.")]
        public int framesPerBatchLimit = 100;

        [Tooltip("Number of pooled FlatBufferBuilders. Increasing this can smooth out bursts but uses more memory.")]
        public int writerPoolSize = 8;

        [Header("Reader Settings")]
        [Tooltip("Size of the frame batch pool. Determines how many decoded batches are kept in memory.")]
        public int readerBatchPoolSize = 60;

        [Tooltip("Expected frames per batch for pre-allocation. Should match writer settings.")]
        public int readerFramesPerBatch = 150;

        [Tooltip("Size of the audio buffer pool.")]
        public int audioRawBufferPoolSize = 80;

        [Tooltip("Size of each pooled audio buffer in bytes.")]
        public int audioRawBufferSize = 128 * 1024; // 128KB

        [Header("Audio Settings")]
        [Tooltip("Sample rate (frequency) for audio recording and playback.")]
        public int audioSampleRate = 48000;

        [Tooltip("Bitrate for the Opus audio encoder.")]
        public int audioBitrate = 64000;

        [Tooltip("Frames per second for the Opus encoder.")]
        public int audioOpusFramesPerSecond = 50;

        [Tooltip("Threshold in bytes for flushing the audio encoder's memory stream to disk.")]
        public int audioFlushThresholdBytes = 4 * 1024; // 4KB

        [Tooltip("Size of the PCM ring buffer in seconds for decoding.")]
        public int audioPcmBufferSeconds = 10;

        [Header("Sliding Window Settings")]
        [Tooltip("Number of chunks to load ahead of the current playback time.")]
        public int lookAheadChunks = 20;

        [Header("Audio Gain Settings")]
        [Tooltip("Gain factor for recording. Multiplies microphone samples before encoding. 1.0 = no change.")]
        public float recordGain = 2.0f;

        [Tooltip("Gain factor for playback. Multiplies decoded samples during replay. 1.0 = no change.")]
        public float playbackGain = 2.0f;
    }
}