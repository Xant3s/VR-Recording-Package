using System;
using System.IO;
using Concentus.Structs;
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
        private readonly StreamingRecordingWriter _writer;
        private readonly OpusEncoder _encoder;
        private readonly MemoryStream _oggStream;
        private readonly OpusOggWriteStream _oggWriter;
        private readonly int _sampleRate;
        private readonly int _channels;
        private readonly string _fileName;
        private readonly float _timestamp;

        private long _lastFlushedPosition;
        private float _totalDurationSeconds;
        private int _totalSamplesEncoded;
        private bool _finished;

        public float TotalDurationSeconds => _totalDurationSeconds;

        private const int FLUSH_THRESHOLD_BYTES = 4 * 1024; // 4KB

        public StreamingAudioEncoder(StreamingRecordingWriter writer, int sampleRate, int channels,
            float timestamp, string fileName) {
            _writer = writer;
            _sampleRate = sampleRate;
            _channels = channels;
            _timestamp = timestamp;
            _fileName = fileName;

#pragma warning disable CS0618
            _encoder = new OpusEncoder(sampleRate, channels, OpusApplication.OPUS_APPLICATION_VOIP);
#pragma warning restore CS0618
            _encoder.Bitrate = 64000;

            _oggStream = new MemoryStream();
            _oggWriter = new OpusOggWriteStream(_encoder, _oggStream);
            _lastFlushedPosition = 0;
            _totalSamplesEncoded = 0;
            _finished = false;
        }

        /// <summary>
        /// Encode incoming audio samples. Call from the mic callback (main thread).
        /// Periodically flushes accumulated bytes to disk as AudioChunks.
        /// Uses ArrayPool to avoid allocations.
        /// </summary>
        public void EncodeSamples(float[] samples, int count) {
            if (_finished || samples == null || count <= 0) return;

            int frameSize = _sampleRate / 50; // 20ms frames
            int samplesPerFrame = frameSize * _channels;
            
            var shortBuffer = System.Buffers.ArrayPool<short>.Shared.Rent(samplesPerFrame);

            try {
                for (int offset = 0; offset < count; offset += samplesPerFrame) {
                    int remaining = count - offset;
                    int frameSamples = Math.Min(samplesPerFrame, remaining);

                    for (int i = 0; i < frameSamples; i++) {
                        shortBuffer[i] = (short)(Mathf.Clamp(samples[offset + i], -1f, 1f) * short.MaxValue);
                    }
                    // Zero pad if needed
                    for (int i = frameSamples; i < samplesPerFrame; i++) {
                        shortBuffer[i] = 0;
                    }

                    _oggWriter.WriteSamples(shortBuffer, 0, frameSize);
                    _totalSamplesEncoded += frameSamples;
                }
            }
            finally {
                System.Buffers.ArrayPool<short>.Shared.Return(shortBuffer);
            }

            _totalDurationSeconds = (float)_totalSamplesEncoded / _sampleRate / _channels;

            // Periodically flush to disk
            long newBytes = _oggStream.Length - _lastFlushedPosition;
            if (newBytes >= FLUSH_THRESHOLD_BYTES) {
                FlushToWriter();
            }
        }

        public static void ApplyGain(float[] samples, int count, float gain) {
            for (int i = 0; i < count; i++) {
                samples[i] = Mathf.Clamp(samples[i] * gain, -1f, 1f);
            }
        }

        /// <summary>
        /// Finalize the encoder. Flushes remaining bytes as a final AudioChunk.
        /// </summary>
        public void Finish() {
            _finished = true;
            _oggWriter.Finish();

            // _oggWriter.Finish() may close the underlying MemoryStream.
            // ToArray() works even after disposal, unlike Length/Position.
            byte[] allBytes = _oggStream.ToArray();
            long remaining = allBytes.Length - _lastFlushedPosition;
            if (remaining > 0) {
                byte[] chunk = new byte[remaining];
                Buffer.BlockCopy(allBytes, (int)_lastFlushedPosition, chunk, 0, (int)remaining);
                _lastFlushedPosition = allBytes.Length;
                _writer.AddAudioChunk(chunk, _timestamp, _totalDurationSeconds, _fileName);
            }
        }

        public void Dispose() {
            try { _oggStream?.Dispose(); } catch { }
        }

        private void FlushToWriter() {
            long newBytes = _oggStream.Length - _lastFlushedPosition;
            if (newBytes <= 0) return;

            // Allocates a NEW array to pass to writer job.
            // Optimization for later: Update StreamingRecordingWriter to accept pooled arrays.
            
            byte[] chunk = new byte[newBytes];
            _oggStream.Position = _lastFlushedPosition;
            _oggStream.Read(chunk, 0, (int)newBytes);
            _lastFlushedPosition = _oggStream.Length;
            _oggStream.Position = _oggStream.Length;

            _writer.AddAudioChunk(chunk, _timestamp, _totalDurationSeconds, _fileName);
        }
    }
}
