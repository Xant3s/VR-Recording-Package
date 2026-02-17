using System;
using System.IO;
using Concentus.Structs;
using Concentus.Oggfile;
using UnityEngine;

namespace VRRecorder.AudioRecording {
    /// <summary>
    /// Streaming Opus decoder for use with Unity's AudioClip PCM callbacks.
    /// Decodes Ogg Opus data incrementally — only buffering a small window of decoded samples.
    /// </summary>
    public class StreamingAudioDecoder : IDisposable {
        public const int SampleRate = 48000;
        public const int Channels = 1;

        private readonly MemoryStream _oggStream;
        private OpusDecoder _decoder;
        private OpusOggReadStream _oggReader;

        // Ring buffer of decoded float samples
        private float[] _buffer;
        private int _bufferWritePos;
        private int _bufferReadPos;
        private int _bufferedSamples;

        private int _totalSamplesDecoded;
        private bool _endOfStream;
        private bool _disposed;

        private const int DECODE_BATCH = 4800; // Decode ~100ms at a time (48000 * 0.1)

        public int TotalSamplesDecoded => _totalSamplesDecoded;

        /// <summary>
        /// Creates a streaming decoder from Ogg Opus byte data.
        /// </summary>
        public StreamingAudioDecoder(byte[] oggData) {
            _oggStream = new MemoryStream(oggData);
#pragma warning disable CS0618
            _decoder = new OpusDecoder(SampleRate, Channels);
#pragma warning restore CS0618
            _oggReader = new OpusOggReadStream(_decoder, _oggStream);
            _buffer = new float[SampleRate * 2]; // 2 seconds ring buffer
            _bufferWritePos = 0;
            _bufferReadPos = 0;
            _bufferedSamples = 0;
            _totalSamplesDecoded = 0;
            _endOfStream = false;
        }

        /// <summary>
        /// Unity PCMReaderCallback — fills the output buffer with decoded samples.
        /// Called from the audio thread.
        /// </summary>
        public void OnAudioRead(float[] output) {
            int outputPos = 0;
            int needed = output.Length;

            while (outputPos < needed) {
                // Decode more if buffer is running low
                if (_bufferedSamples < needed && !_endOfStream) {
                    DecodeMore();
                }

                if (_bufferedSamples == 0) {
                    // No more data — fill remainder with silence
                    for (int i = outputPos; i < needed; i++) {
                        output[i] = 0f;
                    }
                    return;
                }

                // Copy from ring buffer to output
                int toCopy = Math.Min(needed - outputPos, _bufferedSamples);
                for (int i = 0; i < toCopy; i++) {
                    output[outputPos++] = _buffer[_bufferReadPos];
                    _bufferReadPos = (_bufferReadPos + 1) % _buffer.Length;
                }
                _bufferedSamples -= toCopy;
            }
        }

        /// <summary>
        /// Unity PCMSetPositionCallback — called when AudioSource.time changes (seeking).
        /// Resets the decoder and skips to the target sample position.
        /// </summary>
        public void OnAudioSetPosition(int newPosition) {
            // Reset decoder state
            _oggStream.Position = 0;
#pragma warning disable CS0618
            _decoder = new OpusDecoder(SampleRate, Channels);
#pragma warning restore CS0618
            _oggReader = new OpusOggReadStream(_decoder, _oggStream);
            _bufferWritePos = 0;
            _bufferReadPos = 0;
            _bufferedSamples = 0;
            _totalSamplesDecoded = 0;
            _endOfStream = false;

            // Skip forward to target position by decoding and discarding
            int samplesToSkip = newPosition;
            while (samplesToSkip > 0 && _oggReader.HasNextPacket) {
                var decoded = _oggReader.DecodeNextPacket();
                if (decoded == null || decoded.Length == 0) continue;

                int samplesInPacket = decoded.Length;
                if (samplesInPacket <= samplesToSkip) {
                    samplesToSkip -= samplesInPacket;
                    _totalSamplesDecoded += samplesInPacket;
                } else {
                    // Partial packet — buffer the remainder
                    int startIdx = samplesToSkip;
                    int count = samplesInPacket - samplesToSkip;
                    for (int i = 0; i < count; i++) {
                        _buffer[_bufferWritePos] = decoded[startIdx + i] / (float)short.MaxValue;
                        _bufferWritePos = (_bufferWritePos + 1) % _buffer.Length;
                    }
                    _bufferedSamples += count;
                    _totalSamplesDecoded += samplesInPacket;
                    samplesToSkip = 0;
                }
            }
        }

        /// <summary>
        /// Estimates the total number of samples in the stream by decoding fully.
        /// Used to determine AudioClip length. Call this once before creating the clip.
        /// After counting, the decoder is reset for playback.
        /// </summary>
        public int CountTotalSamples() {
            int count = 0;
            while (_oggReader.HasNextPacket) {
                var decoded = _oggReader.DecodeNextPacket();
                if (decoded != null) count += decoded.Length;
            }

            // Reset for playback
            _oggStream.Position = 0;
#pragma warning disable CS0618
            _decoder = new OpusDecoder(SampleRate, Channels);
#pragma warning restore CS0618
            _oggReader = new OpusOggReadStream(_decoder, _oggStream);
            _endOfStream = false;
            _totalSamplesDecoded = 0;
            _bufferWritePos = 0;
            _bufferReadPos = 0;
            _bufferedSamples = 0;

            return count;
        }

        private void DecodeMore() {
            int decoded = 0;
            while (decoded < DECODE_BATCH && _oggReader.HasNextPacket) {
                var samples = _oggReader.DecodeNextPacket();
                if (samples == null || samples.Length == 0) continue;

                for (int i = 0; i < samples.Length; i++) {
                    _buffer[_bufferWritePos] = samples[i] / (float)short.MaxValue;
                    _bufferWritePos = (_bufferWritePos + 1) % _buffer.Length;
                }
                _bufferedSamples += samples.Length;
                _totalSamplesDecoded += samples.Length;
                decoded += samples.Length;
            }

            if (!_oggReader.HasNextPacket) {
                _endOfStream = true;
            }
        }

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;
            _oggStream?.Dispose();
        }
    }
}
