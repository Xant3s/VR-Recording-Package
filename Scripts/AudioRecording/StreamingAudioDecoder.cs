using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Concentus.Structs;
using Concentus.Oggfile;
using UnityEngine;
using VRRecorder.Binary;

namespace VRRecorder.AudioRecording {
    /// <summary>
    /// Streaming Opus decoder that reads from a virtual stream backed by the StreamingRecordingReader.
    /// Supports chunk-aware seeking without needing to decode from the beginning.
    /// </summary>
    public class StreamingAudioDecoder : IDisposable {
        public const int SampleRate = 48000;
        public const int Channels = 1;

        private ChunkedAudioStream _chunkedStream; // null if using raw byte[] fallback
        private Stream _oggStream;
        private OpusDecoder _decoder;
        private OpusOggReadStream _oggReader;

        // Ring buffer of decoded float samples
        private float[] _buffer;
        private int _bufferWritePos;
        private int _bufferReadPos;
        private int _bufferedSamples;

        private int _totalSamplesDecoded;
        private volatile bool _disposed;
        private volatile bool _seeking;
        private int _lastSeekTarget = -1;
        private int _lastSeekTime;
        private bool _endOfStream;
        private readonly object _seekLock = new object();

        private const int DECODE_BATCH = 4800; // Decode ~100ms at a time

        public int TotalSamplesDecoded => _totalSamplesDecoded;
        public bool IsSeeking => _seeking;

        public StreamingAudioDecoder(StreamingRecordingReader reader, string fileName) {
            _chunkedStream = new ChunkedAudioStream(reader, fileName);
            _oggStream = _chunkedStream;
            InitializeDecoder();
        }

        public StreamingAudioDecoder(byte[] data) {
            _chunkedStream = null;
            _oggStream = new MemoryStream(data);
            InitializeDecoder();
        }

        private void InitializeDecoder() {
#pragma warning disable CS0618
            _decoder = new OpusDecoder(SampleRate, Channels);
#pragma warning restore CS0618
            
            _oggReader = new OpusOggReadStream(_decoder, _oggStream);
            
            _buffer = new float[SampleRate * 2]; // 2s ring buffer
            _bufferWritePos = 0;
            _bufferReadPos = 0;
            _bufferedSamples = 0;
            _totalSamplesDecoded = 0;
            _endOfStream = false;
        }

        public void OnAudioRead(float[] output) {
            if (_disposed) {
                Array.Clear(output, 0, output.Length);
                return;
            }

            int needed = output.Length;
            int outputPos = 0;

            // Blocking lock: if a background seek holds the lock, the thread blocks.
            // This natively pauses Unity's audio playback engine so it doesn't buffer silence!
            lock(_seekLock) {
                while(_seeking) {
                    Monitor.Wait(_seekLock);
                }

                if(_disposed) {
                    Array.Clear(output, 0, output.Length);
                    return;
                }

                while(outputPos < needed) {
                    if(_bufferedSamples < needed && !_endOfStream) {
                        DecodeMore();
                    }

                    if(_bufferedSamples == 0) {
                        Array.Clear(output, outputPos, needed - outputPos);
                        return;
                    }

                    int toCopy = Math.Min(needed - outputPos, _bufferedSamples);
                    for(int i = 0; i < toCopy; i++) {
                        output[outputPos++] = _buffer[_bufferReadPos];
                        _bufferReadPos = (_bufferReadPos + 1) % _buffer.Length;
                    }
                    _bufferedSamples -= toCopy;
                }
            }
        }

        /// <summary>
        /// Set to true to suppress the next OnAudioSetPosition call.
        /// Used to ignore the spurious seek(0) triggered by AudioClip.Create().
        /// </summary>
        private volatile bool _suppressNextSeek;

        /// <summary>
        /// Call before AudioClip.Create() to suppress the unwanted OnAudioSetPosition(0).
        /// </summary>
        public void SuppressNextSeek() {
            _suppressNextSeek = true;
        }

        /// <summary>
        /// Called by Unity when AudioSource.time is set or the clip loops.
        /// We perform the seek on a background thread so we never block the audio thread.
        /// </summary>
        public void OnAudioSetPosition(int newPosition) {
            // AudioClip.Create() always triggers OnAudioSetPosition(0) during construction.
            // We suppress this to avoid an unwanted seek to position 0.
            if (_suppressNextSeek) {
                _suppressNextSeek = false;
                Debug.Log($"[AudioDebug] OnAudioSetPosition: {newPosition} samples. SUPPRESSED (initial clip creation).");
                return;
            }

            // If we're already at this position and not currently seeking, skip.
            // This prevents Play()/UnPause() from triggering redundant seeks after
            // a seek has already completed to this position.
            if (newPosition == _lastSeekTarget && !_seeking) {
                 Debug.Log($"[AudioDebug] OnAudioSetPosition: {newPosition} samples. SKIPPED (already at this position).");
                 return;
            }

            Debug.Log($"[AudioDebug] OnAudioSetPosition: {newPosition} samples. Triggering background seek.");
            _lastSeekTarget = newPosition;
            _lastSeekTime = Environment.TickCount;
            _seeking = true;
            ThreadPool.QueueUserWorkItem(_ => PerformSeek(newPosition));
        }

        private void PerformSeek(int targetSample) {
            int startTime = Environment.TickCount;
            Debug.Log($"[AudioDebug] PerformSeek started for sample {targetSample}");
            lock (_seekLock) {
                if (_disposed) return;

                if (targetSample != _lastSeekTarget) {
                    Debug.Log($"[AudioDebug] Aborting stale seek for {targetSample}, newer target is {_lastSeekTarget}");
                    return;
                }

                try {
                    // Reset ring buffer
                    _bufferWritePos = 0;
                    _bufferReadPos = 0;
                    _bufferedSamples = 0;
                    _endOfStream = false;

                    if (_chunkedStream != null) {
                        // CHUNK-AWARE SEEK:
                        // Find the chunk whose time range contains the target sample,
                        // seek the stream to that chunk's byte offset,
                        // then skip only the remaining samples within that chunk.
                        float targetTimeSeconds = (float)targetSample / SampleRate;
                        int samplesToSkip;
                        long byteOffset = _chunkedStream.GetByteOffsetForTime(targetTimeSeconds, out samplesToSkip);

                        // Request the target chunk and a few ahead to be loaded
                        _chunkedStream.RequestChunksAroundTime(targetTimeSeconds);

                        // No arbitrary polling loop here anymore. ChunkedAudioStream.Read will dynamically block if cache misses.

                        // Seek the stream to the start of the target chunk
                        Debug.Log($"[AudioDebug] Seeking stream to byte offset {byteOffset}");
                        _oggStream.Position = byteOffset;

                        // Create fresh decoder (Opus state is sequential, must reset)
#pragma warning disable CS0618
                        _decoder = new OpusDecoder(SampleRate, Channels);
#pragma warning restore CS0618
                        _oggReader = new OpusOggReadStream(_decoder, _oggStream);

                        // Skip remaining samples within the target chunk
                        _totalSamplesDecoded = targetSample - samplesToSkip;
                        while (samplesToSkip > 0 && _oggReader.HasNextPacket) {
                            if (_disposed) return;
                            var decoded = _oggReader.DecodeNextPacket();
                            if (decoded == null || decoded.Length == 0) continue;

                            int samplesInPacket = decoded.Length;
                            if (samplesInPacket <= samplesToSkip) {
                                samplesToSkip -= samplesInPacket;
                                _totalSamplesDecoded += samplesInPacket;
                            } else {
                                // Partial packet: keep the tail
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

                        // Pre-decode a small batch so audio is ready immediately
                        if (!_endOfStream) {
                            DecodeMore();
                        }
                    } else {
                        // Legacy MemoryStream path: sequential decode from beginning
                        _oggStream.Position = 0;
#pragma warning disable CS0618
                        _decoder = new OpusDecoder(SampleRate, Channels);
#pragma warning restore CS0618
                        _oggReader = new OpusOggReadStream(_decoder, _oggStream);
                        _totalSamplesDecoded = 0;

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
                }
                catch (ObjectDisposedException) {
                    // Stream was disposed during seek — expected during cleanup
                }
                catch (Exception e) {
                    Debug.LogError($"[StreamingAudioDecoder] Seek error: {e}");
                }
                finally {
                    if (targetSample == _lastSeekTarget) {
                        _seeking = false;
                        Monitor.PulseAll(_seekLock);
                    }
                    Debug.Log($"[AudioDebug] PerformSeek finished in {Environment.TickCount - startTime}ms. Buffered: {_bufferedSamples} samples.");
                }
            }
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
                Monitor.PulseAll(_seekLock);
            }
        }
    }

    /// <summary>
    /// Virtual stream that reads audio chunks on demand from the reader.
    /// Exposes a continuous byte stream interface for OpusOggReadStream.
    /// Supports chunk-aware seeking via time-based offset calculation.
    /// Timestamps are cached at construction time for zero-allocation lookups.
    /// </summary>
    public class ChunkedAudioStream : Stream {
        private readonly StreamingRecordingReader _reader;
        private readonly string _fileName;
        private readonly List<(int chunkIndex, int size, bool isAnnotation)> _chunks;
        private readonly long _totalLength;

        // Precomputed cumulative byte offsets for each chunk, for O(1) offset lookup.
        private readonly long[] _chunkByteOffsets;

        // Cached timestamps — immutable once ChunkMap is built, so we store them once.
        private readonly (float startTime, float duration)[] _timestamps;

        private long _position;

        public int ChunkCount => _chunks.Count;

        public ChunkedAudioStream(StreamingRecordingReader reader, string fileName) {
            _reader = reader;
            _fileName = fileName;
            _chunks = _reader.GetAudioChunkList(fileName);
            
            _chunkByteOffsets = new long[_chunks.Count + 1]; // +1 for sentinel
            long cumulative = 0;
            for (int i = 0; i < _chunks.Count; i++) {
                _chunkByteOffsets[i] = cumulative;
                cumulative += _chunks[i].size;
            }
            _chunkByteOffsets[_chunks.Count] = cumulative; // sentinel = total length
            _totalLength = cumulative;

            // Cache timestamps once (they never change after ChunkMap is built)
            var ts = _reader.GetAudioChunkTimestamps(fileName);
            _timestamps = ts != null ? ts.ToArray() : Array.Empty<(float, float)>();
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

        /// <summary>
        /// Binary search for the local chunk index whose time range contains timeSeconds.
        /// Returns the last chunk index if time exceeds all chunks.
        /// </summary>
        private int FindChunkForTime(float timeSeconds) {
            if (_timestamps.Length == 0) return 0;
            if (_timestamps.Length == 1) return 0;

            // Binary search: chunks are sorted by startTime
            int lo = 0, hi = _timestamps.Length - 1;
            while (lo < hi) {
                int mid = lo + (hi - lo + 1) / 2;
                if (_timestamps[mid].startTime <= timeSeconds)
                    lo = mid;
                else
                    hi = mid - 1;
            }
            return lo;
        }

        /// <summary>
        /// Given a target time in seconds, returns the byte offset of the chunk that
        /// contains that time, and outputs the number of PCM samples to skip within
        /// that chunk to reach the exact target time.
        /// </summary>
        public long GetByteOffsetForTime(float timeSeconds, out int samplesToSkipInChunk) {
            samplesToSkipInChunk = 0;
            if (_chunks.Count == 0) return 0;

            if (_timestamps.Length == 0) {
                // Fallback: linear interpolation
                float fraction = Mathf.Clamp01(timeSeconds * StreamingAudioDecoder.SampleRate / (float)(_totalLength * 8));
                return Math.Max(0, (long)(fraction * _totalLength));
            }

            int targetChunkIdx = FindChunkForTime(timeSeconds);

            // Calculate samples to skip within this chunk
            float timeIntoChunk = timeSeconds - _timestamps[targetChunkIdx].startTime;
            samplesToSkipInChunk = Math.Max(0, (int)(timeIntoChunk * StreamingAudioDecoder.SampleRate));

            return _chunkByteOffsets[targetChunkIdx];
        }

        /// <summary>
        /// Requests chunks around the given time to be loaded into the AudioWindow.
        /// </summary>
        public void RequestChunksAroundTime(float timeSeconds) {
            if (_timestamps.Length == 0) return;

            int targetChunkLocalIdx = FindChunkForTime(timeSeconds);

            // Request target chunk and a few ahead
            for (int i = 0; i < 5 && targetChunkLocalIdx + i < _chunks.Count; i++) {
                var c = _chunks[targetChunkLocalIdx + i];
                _reader.RequestAudioChunk(c.chunkIndex, c.isAnnotation);
            }
        }

        /// <summary>
        /// Checks if chunks around the given time are loaded.
        /// </summary>
        public bool AreChunksLoadedAroundTime(float timeSeconds) {
            if (_timestamps.Length == 0) return true;

            int targetChunkLocalIdx = FindChunkForTime(timeSeconds);

            // Check that the target chunk and the next one are loaded
            int checkCount = Math.Min(2, _chunks.Count - targetChunkLocalIdx);
            for (int i = 0; i < checkCount; i++) {
                var c = _chunks[targetChunkLocalIdx + i];
                if (!_reader.IsAudioChunkLoaded(c.chunkIndex, c.isAnnotation))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Returns the ManualResetEventSlim that is signaled when audio chunks are loaded.
        /// Used by PerformSeek to wait efficiently instead of Thread.Sleep polling.
        /// </summary>
        public ManualResetEventSlim GetChunkLoadedEvent() {
            if (_chunks.Count == 0) return null;
            return _reader.GetAudioChunkLoadedEvent(_chunks[0].isAnnotation);
        }

        public override int Read(byte[] buffer, int offset, int count) {
            if (_position >= _totalLength) return 0;

            int bytesRead = 0;
            int remaining = count;

            // Binary search for starting chunk using precomputed offsets
            int startChunkIdx = FindChunkForPosition(_position);
            
            // Read loop
            for (int i = startChunkIdx; i < _chunks.Count && remaining > 0; i++) {
                var (globalIdx, size, isAnnot) = _chunks[i];
                long chunkStart = _chunkByteOffsets[i];

                long readStartInChunk = _position - chunkStart;
                int readLen = (int)Math.Min(remaining, size - readStartInChunk);

                if (readLen > 0) {
                    // Fetch chunk data (cached or loaded)
                    var audioBuffer = _reader.GetAudioChunkData(globalIdx, isAnnot);
                    
                    if (audioBuffer.Data == null || audioBuffer.Size < readLen) {
                        // Cache miss -> Block and wait for it! 
                        // Returning zeroes corrupts the Ogg byte stream, leading to silenced playback.
                        _reader.RequestAudioChunk(globalIdx, isAnnot);
                        var loadedEvent = _reader.GetAudioChunkLoadedEvent(isAnnot);
                        
                        // Wait with timeout to prevent infinite freezes on broken files
                        int waitStartWait = Environment.TickCount;
                        while (!_reader.IsAudioChunkLoaded(globalIdx, isAnnot) && (Environment.TickCount - waitStartWait < 2000)) {
                            if (loadedEvent != null) {
                                loadedEvent.Wait(10);
                            } else {
                                Thread.Sleep(5);
                            }
                        }
                        
                        // Re-fetch now that we waited
                        audioBuffer = _reader.GetAudioChunkData(globalIdx, isAnnot);
                    }

                    if (audioBuffer.Data != null && audioBuffer.Size >= readLen) {
                        Buffer.BlockCopy(audioBuffer.Data, (int)readStartInChunk, buffer, offset + bytesRead, readLen);
                    } else {
                        // Hard failure, still not loaded after 2 seconds.
                        Array.Clear(buffer, offset + bytesRead, readLen);
                        Debug.LogError($"[ChunkedAudioStream] FATAL: Cache miss for chunk {globalIdx} after 2000ms wait. Corrupting Ogg stream with zeroes.");
                    }

                    _position += readLen;
                    bytesRead += readLen;
                    remaining -= readLen;
                }
            }

            return bytesRead;
        }

        /// <summary>
        /// Binary search for the chunk index that contains the given byte position.
        /// </summary>
        private int FindChunkForPosition(long position) {
            int lo = 0, hi = _chunks.Count - 1;
            while (lo <= hi) {
                int mid = lo + (hi - lo) / 2;
                if (position < _chunkByteOffsets[mid])
                    hi = mid - 1;
                else if (position >= _chunkByteOffsets[mid + 1]) // +1 sentinel is safe
                    lo = mid + 1;
                else
                    return mid;
            }
            return Math.Max(0, Math.Min(lo, _chunks.Count - 1));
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
