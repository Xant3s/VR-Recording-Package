using System;
using System.IO;
using Concentus;
using Concentus.Enums;
using Concentus.Oggfile;
using UnityEngine;

namespace VRRecorder.Binary {
    /// <summary>
    /// Live Ogg Opus encoder that streams encoded audio to disk via a StreamingRecordingWriter.
    /// Periodically flushes accumulated Ogg bytes as AudioChunk entries.
    /// On deserialization, chunks with the same fileName are concatenated to reconstruct
    /// the complete Ogg file.
    /// </summary>
    public class StreamingAudioEncoder : IDisposable {
        private readonly StreamingRecordingWriter writer;
        private readonly IOpusEncoder encoder;
        private readonly MemoryStream oggStream;
        private readonly OpusOggWriteStream oggWriter;
        private readonly int sampleRate;
        private readonly int channels;
        private readonly string fileName;
        private readonly float timestamp;

        private long lastFlushedPosition;
        private float totalDurationSeconds;
        private int totalSamplesEncoded;
        private bool finished;

        public float TotalDurationSeconds => totalDurationSeconds;

        private const int flushThresholdBytes = 4 * 1024; // 4KB

        public StreamingAudioEncoder(StreamingRecordingWriter writer, int sampleRate, int channels,
            float timestamp, string fileName) {
            this.writer = writer;
            this.sampleRate = sampleRate;
            this.channels = channels;
            this.timestamp = timestamp;
            this.fileName = fileName;

            encoder = OpusCodecFactory.CreateEncoder(sampleRate, channels, OpusApplication.OPUS_APPLICATION_VOIP);
            encoder.Bitrate = 64000;

            oggStream = new MemoryStream();
            oggWriter = new OpusOggWriteStream(encoder, oggStream);
            lastFlushedPosition = 0;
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

            var frameSize = sampleRate / 50; // 20ms frames
            var samplesPerFrame = frameSize * channels;

            var shortBuffer = System.Buffers.ArrayPool<short>.Shared.Rent(samplesPerFrame);

            try {
                for(var offset = 0; offset < count; offset += samplesPerFrame) {
                    var remaining = count - offset;
                    var frameSamples = Math.Min(samplesPerFrame, remaining);

                    for(var i = 0; i < frameSamples; i++) {
                        shortBuffer[i] = (short)(Mathf.Clamp(samples[offset + i], -1f, 1f) * short.MaxValue);
                    }

                    // Zero pad if needed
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

            totalDurationSeconds = (float)totalSamplesEncoded / sampleRate / channels;

            // Periodically flush to disk
            var newBytes = oggStream.Length - lastFlushedPosition;
            if(newBytes >= flushThresholdBytes) {
                FlushToWriter();
            }
        }

        public static void ApplyGain(float[] samples, int count, float gain) {
            for(var i = 0; i < count; i++) {
                samples[i] = Mathf.Clamp(samples[i] * gain, -1f, 1f);
            }
        }

        /// <summary>
        /// Finalize the encoder. Flushes remaining bytes as a final AudioChunk.
        /// </summary>
        public void Finish() {
            finished = true;
            oggWriter.Finish();

            // _oggWriter.Finish() may close the underlying MemoryStream.
            // ToArray() works even after disposal, unlike Length/Position.
            var allBytes = oggStream.ToArray();
            var remaining = allBytes.Length - lastFlushedPosition;
            if(remaining > 0) {
                var chunk = new byte[remaining];
                Buffer.BlockCopy(allBytes, (int)lastFlushedPosition, chunk, 0, (int)remaining);
                lastFlushedPosition = allBytes.Length;
                writer.AddAudioChunk(chunk, timestamp, totalDurationSeconds, fileName);
            }
        }

        public void Dispose() {
            try {
                oggStream?.Dispose();
            }
            catch {
            }
        }

        private void FlushToWriter() {
            var newBytes = oggStream.Length - lastFlushedPosition;
            if(newBytes <= 0) return;

            // Allocates a NEW array to pass to writer job.
            // Optimization for later: Update StreamingRecordingWriter to accept pooled arrays.

            var chunk = new byte[newBytes];
            oggStream.Position = lastFlushedPosition;
            oggStream.Read(chunk, 0, (int)newBytes);
            lastFlushedPosition = oggStream.Length;
            oggStream.Position = oggStream.Length;

            writer.AddAudioChunk(chunk, timestamp, totalDurationSeconds, fileName);
        }
    }
}