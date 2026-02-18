// This file is being completely rewritten to support sliding window streaming.
// The previous implementation buffering the entire Ogg stream in memory is removed.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Concentus.Structs;
using Concentus.Oggfile;
using UnityEngine;
using VRRecorder.Binary; // For StreamingRecordingReader

namespace VRRecorder.AudioRecording {
    /// <summary>
    /// Streaming Opus decoder that reads from a virtual stream backed by the StreamingRecordingReader.
    /// Does not hold the entire audio file in memory.
    /// </summary>
    public class StreamingAudioDecoder : IDisposable {
        public const int SampleRate = 48000;
        public const int Channels = 1;

        private Stream _oggStream;
        private OpusDecoder _decoder;
        private OpusOggReadStream _oggReader;

        // Ring buffer of decoded float samples
        private float[] _buffer;
        private int _bufferWritePos;
        private int _bufferReadPos;
        private int _bufferedSamples;
        private int _outputSampleRate;

        private int _totalSamplesDecoded;
        private bool _endOfStream;
        private volatile bool _disposed;
        private volatile bool _seeking;
        private readonly object _seekLock = new object();

        private const int DECODE_BATCH = 4800; // Decode ~100ms at a time

        public int TotalSamplesDecoded => _totalSamplesDecoded;

        public StreamingAudioDecoder(StreamingRecordingReader reader, string fileName, int outputSampleRate = SampleRate) {
            _outputSampleRate = outputSampleRate;
            // Create a virtual stream that reads chunks on demand
            _oggStream = new ChunkedAudioStream(reader, fileName);
            InitializeDecoder();
        }

        public StreamingAudioDecoder(byte[] data, int outputSampleRate = SampleRate) {
            _outputSampleRate = outputSampleRate;
            _oggStream = new MemoryStream(data);
            InitializeDecoder();
        }

        private void InitializeDecoder() {
#pragma warning disable CS0618
            _decoder = new OpusDecoder(SampleRate, Channels);
#pragma warning restore CS0618
            
            _oggReader = new OpusOggReadStream(_decoder, _oggStream);
            
            _buffer = new float[Mathf.Max(_outputSampleRate, SampleRate) * 2]; // 2s buffer (safe size)
            _bufferWritePos = 0;
            _bufferReadPos = 0;
            _bufferedSamples = 0;
            _totalSamplesDecoded = 0;
            _endOfStream = false;
        }

        public void OnAudioRead(float[] output) {
            if (_disposed || _seeking) {
                Array.Clear(output, 0, output.Length);
                return;
            }

            // Non-blocking lock: if a background seek holds the lock, output silence
            // instead of blocking the audio thread.
            bool lockTaken = false;
            try {
                Monitor.TryEnter(_seekLock, ref lockTaken);
                if (!lockTaken || _seeking) {
                    Array.Clear(output, 0, output.Length);
                    return;
                }

                int outputPos = 0;
                int needed = output.Length;

                while (outputPos < needed) {
                    if (_bufferedSamples < needed && !_endOfStream) {
                        DecodeMore();
                    }

                    if (_bufferedSamples == 0) {
                        Array.Clear(output, outputPos, needed - outputPos);
                        return;
                    }

                    int toCopy = Math.Min(needed - outputPos, _bufferedSamples);
                    for (int i = 0; i < toCopy; i++) {
                        output[outputPos++] = _buffer[_bufferReadPos];
                        _bufferReadPos = (_bufferReadPos + 1) % _buffer.Length;
                    }
                    _bufferedSamples -= toCopy;
                }
            }
            finally {
                if (lockTaken) Monitor.Exit(_seekLock);
            }
        }

        public void OnAudioSetPosition(int newPosition) {
            // Move the expensive sequential decode to a background thread.
            // OnAudioRead outputs silence while the seek is in progress.
            _seeking = true;
            ThreadPool.QueueUserWorkItem(_ => PerformSeek(newPosition));
        }

        private void PerformSeek(int targetSample) {
            lock (_seekLock) {
                if (_disposed) return;

                try {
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

                    int samplesToSkip = targetSample;
                    while (samplesToSkip > 0 && _oggReader.HasNextPacket) {
                        if (_disposed) return;

                        var decoded = _oggReader.DecodeNextPacket();
                        if (decoded == null || decoded.Length == 0) continue;

                        int samplesInPacket = decoded.Length;
                        if (samplesInPacket <= samplesToSkip) {
                            samplesToSkip -= samplesInPacket;
                            _totalSamplesDecoded += samplesInPacket;
                        } else {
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
                catch (ObjectDisposedException) {
                    // Stream was disposed during seek — expected during cleanup
                }
                catch (Exception e) {
                    Debug.LogError($"[StreamingAudioDecoder] Seek error: {e}");
                }
                finally {
                    _seeking = false;
                }
            }
        }

        public int CountTotalSamples() {
            // Parsing whole file is expensive with sliding window (causes sequential load).
            // But required if we don't have metadata duration.
            long originalPos = _oggStream.Position;
            _oggStream.Position = 0;
            
#pragma warning disable CS0618
            var tempDecoder = new OpusDecoder(SampleRate, Channels);
#pragma warning restore CS0618
            var tempReader = new OpusOggReadStream(tempDecoder, _oggStream);
            
            int count = 0;
            while (tempReader.HasNextPacket) {
                var d = tempReader.DecodeNextPacket();
                if (d != null) count += d.Length;
            }

            _oggStream.Position = originalPos;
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
            // Wait for any in-progress background seek to finish before disposing the stream
            lock (_seekLock) {
                _oggStream?.Dispose();
            }
        }
    }

    /// <summary>
    /// Virtual stream that reads audio chunks on demand from the reader.
    /// Exposes a continuous byte stream interface for OpusOggReadStream.
    /// </summary>
    public class ChunkedAudioStream : Stream {
        private readonly StreamingRecordingReader _reader;
        private readonly string _fileName;
        private readonly List<(int chunkIndex, int size, bool isAnnotation)> _chunks;
        private readonly long _totalLength;

        private long _position;

        public ChunkedAudioStream(StreamingRecordingReader reader, string fileName) {
            _reader = reader;
            _fileName = fileName;
            _chunks = _reader.GetAudioChunkList(fileName);
            
            _totalLength = 0;
            foreach (var c in _chunks) _totalLength += c.size;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _totalLength;
        public override long Position {
            get => _position;
            set {
                if (value < 0) _position = 0;
                else if (value > _totalLength) _position = _totalLength;
                else _position = value;
            }
        }

        public override int Read(byte[] buffer, int offset, int count) {
            if (_position >= _totalLength) return 0;

            int bytesRead = 0;
            int remaining = count;

            long scanPos = 0;
            int startChunkIdx = 0;
            
            // Optimization: could binary search or track last access, but list is small.
            for(int i=0; i<_chunks.Count; i++) {
                if (_position >= scanPos && _position < scanPos + _chunks[i].size) {
                    startChunkIdx = i;
                    break;
                }
                scanPos += _chunks[i].size;
            }
            
            // Read loop
            for (int i = startChunkIdx; i < _chunks.Count && remaining > 0; i++) {
                var (globalIdx, size, isAnnot) = _chunks[i];
                long chunkStart = scanPos;

                long readStartInChunk = _position - chunkStart;
                int readLen = (int)Math.Min(remaining, size - readStartInChunk);

                if (readLen > 0) {
                    // Fetch chunk data (cached or loaded)
                    var audioBuffer = _reader.GetAudioChunkData(globalIdx, isAnnot);
                    
                    if (audioBuffer.Data != null && audioBuffer.Size == size) {
                        Buffer.BlockCopy(audioBuffer.Data, (int)readStartInChunk, buffer, offset + bytesRead, readLen);
                    } else {
                        // Missing data (cache miss) -> Silence
                        // This prevents blocking the audio thread.
                        Array.Clear(buffer, offset + bytesRead, readLen);
                    }

                    _position += readLen;
                    bytesRead += readLen;
                    remaining -= readLen;
                }
                
                scanPos += size;
            }

            return bytesRead;
        }

        public override long Seek(long offset, SeekOrigin origin) {
            switch (origin) {
                case SeekOrigin.Begin: Position = offset; break;
                case SeekOrigin.Current: Position += offset; break;
                case SeekOrigin.End: Position = Length + offset; break;
            }
            return Position;
        }

        public override void Flush() { }
        public override void SetLength(long value) { }
        public override void Write(byte[] buffer, int offset, int count) { }
    }
}
