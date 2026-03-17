using System;
using System.IO;
using Concentus;
using Concentus.Enums;
using Concentus.Oggfile;
using Unity.Profiling;
using UnityEngine;

namespace VRRecorder.Binary {
    /// <summary>
    /// Live Ogg Opus encoder that streams encoded audio to disk via a StreamingRecordingWriter.
    /// Periodically flushes accumulated Ogg bytes as AudioChunk entries.
    /// On deserialization, chunks with the same streamId are concatenated to reconstruct
    /// the complete Ogg file.
    /// </summary>
    public class StreamingAudioEncoder : IDisposable {
        internal static readonly ProfilerMarker AudioEncodeMarker = new("VRRec.AudioEncode");

        private readonly StreamingRecordingWriter writer;
        private readonly OpusOggWriteStream oggWriter;
        private readonly MemoryStream oggStream;
        private readonly int sampleRate;
        private readonly int channels;
        private readonly string streamId;
        private readonly float timestamp;
        private int totalSamplesEncoded;
        private bool finished;

        public float TotalDurationSeconds { get; private set; }


        public StreamingAudioEncoder(StreamingRecordingWriter writer, int sampleRate, int channels, float timestamp, string streamId) {
            this.writer = writer;
            this.sampleRate = sampleRate;
            this.channels = channels;
            this.timestamp = timestamp;
            this.streamId = streamId;

            var encoder = OpusCodecFactory.CreateEncoder(sampleRate, channels, OpusApplication.OPUS_APPLICATION_VOIP);
            encoder.Bitrate = StreamingSettings.Instance.audioBitrate;

            oggStream = new MemoryStream();
            oggWriter = new OpusOggWriteStream(encoder, oggStream);
            totalSamplesEncoded = 0;
            finished = false;
        }

        /// <summary>
        /// Encode incoming audio samples. Call from the mic callback (main thread).
        /// Periodically flushes accumulated bytes to disk as AudioChunks.
        /// Uses ArrayPool to avoid allocations.
        /// </summary>
        public void EncodeSamples(float[] samples, int count) {
            if(finished || samples == null || count <= 0) return;
            using var _ = AudioEncodeMarker.Auto();

            var frameSize = sampleRate / StreamingSettings.Instance.audioOpusFramesPerSecond; // 20ms frames by default (50 FPS)
            var samplesPerFrame = frameSize * channels;

            var shortBuffer = System.Buffers.ArrayPool<short>.Shared.Rent(samplesPerFrame);

            try {
                for(var offset = 0; offset < count; offset += samplesPerFrame) {
                    var remaining = count - offset;
                    var frameSamples = Math.Min(samplesPerFrame, remaining);

                    for(var i = 0; i < frameSamples; i++) {
                        shortBuffer[i] = (short)(Mathf.Clamp(samples[offset + i], -1f, 1f) * short.MaxValue);
                    }

                    for(var i = frameSamples; i < samplesPerFrame; i++) {
                        shortBuffer[i] = 0;
                    }

                    oggWriter.WriteSamples(shortBuffer, 0, frameSize);
                    totalSamplesEncoded += frameSamples;
                }
            }
            finally {
                System.Buffers.ArrayPool<short>.Shared.Return(shortBuffer);
            }

            TotalDurationSeconds = (float)totalSamplesEncoded / sampleRate / channels;

            // Periodically flush to disk
            if(oggStream.Position >= StreamingSettings.Instance.audioFlushThresholdBytes) {
                FlushToWriter();
            }
        }

        /// <summary>
        /// Finalize the encoder. Flushes remaining bytes as a final AudioChunk.
        /// </summary>
        public void Finish() {
            finished = true;
            oggWriter.Finish();

            // oggWriter.Finish() may close the underlying MemoryStream.
            // ToArray() works even after disposal, unlike GetBuffer()/Position.
            var allBytes = oggStream.ToArray();
            if(allBytes.Length > 0) {
                writer.AddAudioChunk(allBytes, timestamp, TotalDurationSeconds, streamId);
            }
        }

        public void Dispose() {
            try {
                oggStream?.Dispose();
            }
            catch(Exception) {
                // ignored
            }
        }

        private void FlushToWriter() {
            var length = (int)oggStream.Position;
            if(length <= 0) return;

            var chunk = new byte[length];
            Buffer.BlockCopy(oggStream.GetBuffer(), 0, chunk, 0, length);

            writer.AddAudioChunk(chunk, timestamp, TotalDurationSeconds, streamId);

            oggStream.SetLength(0);
            oggStream.Position = 0;
        }
    }
}