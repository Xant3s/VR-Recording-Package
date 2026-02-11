using System;
using System.IO;
using Concentus.Structs;
using Concentus.Enums;
using Concentus.Oggfile;
using UnityEngine;

namespace VRRecorder.Binary {
    /// <summary>
    /// Live Ogg Opus encoder that streams encoded audio chunks to a StreamingRecordingWriter.
    /// Call EncodeSamples() from the mic callback, then Finish() when recording stops.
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

        // Flush interval: accumulate roughly this many bytes before pushing a chunk
        private const int FLUSH_THRESHOLD_BYTES = 32 * 1024; // 32KB

        /// <summary>
        /// Create a streaming audio encoder.
        /// </summary>
        /// <param name="writer">The streaming writer to push audio chunks to</param>
        /// <param name="sampleRate">Audio sample rate (e.g., 48000)</param>
        /// <param name="channels">Number of audio channels (1 = mono, 2 = stereo)</param>
        /// <param name="timestamp">Recording timestamp for the audio</param>
        /// <param name="fileName">Filename for the audio recording</param>
        public StreamingAudioEncoder(StreamingRecordingWriter writer, int sampleRate, int channels,
            float timestamp, string fileName) {
            _writer = writer;
            _sampleRate = sampleRate;
            _channels = channels;
            _timestamp = timestamp;
            _fileName = fileName;

            _encoder = new OpusEncoder(sampleRate, channels, OpusApplication.OPUS_APPLICATION_VOIP);
            _encoder.Bitrate = 64000; // 64 kbps

            _oggStream = new MemoryStream();
            _oggWriter = new OpusOggWriteStream(_encoder, _oggStream);
            _lastFlushedPosition = 0;
            _totalSamplesEncoded = 0;
        }

        /// <summary>
        /// Encode incoming audio samples. Call from the mic callback (main thread).
        /// Samples should be float [-1, 1]. Automatically flushes chunks to the writer.
        /// </summary>
        public void EncodeSamples(float[] samples, int count) {
            if (samples == null || count <= 0) return;

            // Convert float samples to short for Concentus
            int frameSize = _sampleRate / 50; // 20ms frames
            int samplesPerFrame = frameSize * _channels;

            // Process in frame-sized chunks
            var shortBuffer = new short[samplesPerFrame];

            for (int offset = 0; offset < count; offset += samplesPerFrame) {
                int remaining = count - offset;
                int frameSamples = Math.Min(samplesPerFrame, remaining);

                // Convert float to short
                for (int i = 0; i < frameSamples; i++) {
                    shortBuffer[i] = (short)(Mathf.Clamp(samples[offset + i], -1f, 1f) * short.MaxValue);
                }

                // Pad remainder with silence if needed
                for (int i = frameSamples; i < samplesPerFrame; i++) {
                    shortBuffer[i] = 0;
                }

                _oggWriter.WriteSamples(shortBuffer, 0, frameSize);
                _totalSamplesEncoded += frameSamples;
            }

            _totalDurationSeconds = (float)_totalSamplesEncoded / _sampleRate / _channels;

            // Check if we should flush
            TryFlush();
        }

        /// <summary>
        /// Apply gain to samples before encoding.
        /// </summary>
        public static void ApplyGain(float[] samples, int count, float gain) {
            for (int i = 0; i < count; i++) {
                samples[i] = Mathf.Clamp(samples[i] * gain, -1f, 1f);
            }
        }

        /// <summary>
        /// Finalize the encoder. Must be called when recording stops.
        /// Flushes any remaining encoded data as a final audio chunk.
        /// Note: OpusOggWriteStream.Finish() closes the underlying MemoryStream,
        /// so we use ToArray() which works on closed MemoryStreams.
        /// </summary>
        public void Finish() {
            _oggWriter.Finish();

            // ToArray() works even after the stream is closed/disposed
            byte[] allBytes = _oggStream.ToArray();
            long newBytes = allBytes.Length - _lastFlushedPosition;
            if (newBytes > 0) {
                byte[] chunk = new byte[newBytes];
                Array.Copy(allBytes, _lastFlushedPosition, chunk, 0, newBytes);
                _lastFlushedPosition = allBytes.Length;
                _writer.AddAudioChunk(chunk, _timestamp, _totalDurationSeconds, _fileName);
            }
        }

        public void Dispose() {
            // Stream may already be closed by Finish(), suppress errors
            try { _oggStream?.Dispose(); } catch { }
        }

        private void TryFlush() {
            long newBytes = _oggStream.Length - _lastFlushedPosition;
            if (newBytes >= FLUSH_THRESHOLD_BYTES) {
                FlushToWriter();
            }
        }

        private void FlushToWriter() {
            long newBytes = _oggStream.Length - _lastFlushedPosition;
            if (newBytes <= 0) return;

            byte[] chunk = new byte[newBytes];
            _oggStream.Position = _lastFlushedPosition;
            _oggStream.Read(chunk, 0, chunk.Length);
            _lastFlushedPosition = _oggStream.Length;
            _oggStream.Position = _oggStream.Length;

            _writer.AddAudioChunk(chunk, _timestamp, _totalDurationSeconds, _fileName);
        }
    }
}
