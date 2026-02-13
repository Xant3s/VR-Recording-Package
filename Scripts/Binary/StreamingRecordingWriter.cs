using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Google.FlatBuffers;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Streaming binary recording writer using a producer-consumer pattern.
    /// The producer (main thread) serializes frames into pooled FlatBufferBuilders
    /// and queues them. The consumer (background thread) writes them to a FileStream.
    /// Supports both new recordings and append mode for annotations.
    /// </summary>
    public class StreamingRecordingWriter : IDisposable {
        private const string FILE_IDENTIFIER = "VRRC";
        private const int VERSION = 1;
        private const int TARGET_CHUNK_SIZE = 128 * 1024; // 128KB
        private const int FRAMES_PER_BATCH_LIMIT = 100;
        private const int POOL_SIZE = 8;

        // IO
        private readonly FileStream _fileStream;
        private readonly BinaryWriter _binaryWriter;
        private readonly long _headerPosition;

        // Pool & Queues
        private readonly ChunkPool _pool;
        private readonly BlockingCollection<IWriteJob> _jobQueue;
        private readonly ConcurrentQueue<(ulong id, ulong offset, uint size, ChunkType type)> _chunkMetadata;
        private readonly Task _consumerTask;

        // Current batch state (main thread only)
        private FlatBufferBuilder _currentBuilder;
        private readonly List<Offset<Frame>> _currentBatchFrames;

        // State
        private ulong _idCounter = 1;
        private bool _disposed;

        // Append mode: pre-existing index entries
        private readonly List<(ulong id, ulong offset, uint size, ChunkType type)> _existingEntries;

        /// <summary>
        /// All index entries (existing + new). Available after Dispose().
        /// </summary>
        public IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> IndexEntries {
            get {
                var all = new List<(ulong id, ulong offset, uint size, ChunkType type)>(_existingEntries);
                all.AddRange(_chunkMetadata);
                return all;
            }
        }

        /// <summary>
        /// Total time the main thread spent blocked on pool/queue operations (microseconds).
        /// </summary>
        public double BlockedTimeMicroseconds => _pool.BlockedTimeMicroseconds;

        #region Constructors

        /// <summary>
        /// Create a new streaming writer for a new recording file.
        /// </summary>
        public StreamingRecordingWriter(string filePath) {
            _fileStream = new FileStream(filePath, FileMode.Create, FileAccess.ReadWrite);
            _binaryWriter = new BinaryWriter(_fileStream);
            _existingEntries = new List<(ulong, ulong, uint, ChunkType)>();

            _pool = new ChunkPool(POOL_SIZE, TARGET_CHUNK_SIZE);
            _jobQueue = new BlockingCollection<IWriteJob>(POOL_SIZE);
            _chunkMetadata = new ConcurrentQueue<(ulong, ulong, uint, ChunkType)>();
            _currentBatchFrames = new List<Offset<Frame>>();

            _headerPosition = 0;
            WriteHeader();

            _consumerTask = Task.Run(ConsumerLoop);
            _currentBuilder = _pool.Acquire();
        }

        /// <summary>
        /// Create a streaming writer in append mode for an existing file.
        /// Appends to end of file, preserving existing entries.
        /// </summary>
        public StreamingRecordingWriter(FileStream existingStream,
            List<(ulong id, ulong offset, uint size, ChunkType type)> existingEntries) {
            _fileStream = existingStream;
            _binaryWriter = new BinaryWriter(_fileStream);
            _existingEntries = new List<(ulong, ulong, uint, ChunkType)>(existingEntries);
            _headerPosition = 0;

            // Set ID counter past existing entries
            foreach (var e in existingEntries) {
                if (e.id >= _idCounter) _idCounter = e.id + 1;
            }

            _pool = new ChunkPool(POOL_SIZE, TARGET_CHUNK_SIZE);
            _jobQueue = new BlockingCollection<IWriteJob>(POOL_SIZE);
            _chunkMetadata = new ConcurrentQueue<(ulong, ulong, uint, ChunkType)>();
            _currentBatchFrames = new List<Offset<Frame>>();

            _consumerTask = Task.Run(ConsumerLoop);
            _currentBuilder = _pool.Acquire();
        }

        #endregion

        #region Producer API (Main Thread)

        public void AddFrame(Core.Frame frame) {
            var frameOffset = VRRecordingWriter.CreateFrame(_currentBuilder, frame);
            _currentBatchFrames.Add(frameOffset);

            if (_currentBatchFrames.Count >= FRAMES_PER_BATCH_LIMIT ||
                _currentBuilder.Offset >= TARGET_CHUNK_SIZE) {
                FlushCurrentBatch();
                _currentBuilder = _pool.Acquire();
            }
        }

        public void AddAudioChunk(byte[] oggData, float timestamp, float durationSeconds, string fileName) {
            _jobQueue.Add(new AudioChunkJob {
                OggData = oggData,
                Timestamp = timestamp,
                DurationSeconds = durationSeconds,
                FileName = fileName
            });
        }

        public void AddMetadata(MotionData data) {
            _jobQueue.Add(new MetadataJob { Data = data });
        }

        public async Task FlushAsync() {
            FlushCurrentBatch();
            
            var tcs = new TaskCompletionSource<bool>();
            _jobQueue.Add(new SyncJob { Tcs = tcs });
            await tcs.Task;
        }

        public void Flush() {
            FlushCurrentBatch();
        }

        /// <summary>
        /// Returns the start index count so callers can track which entries are new.
        /// Used by AppendRecording to collect chunk IDs for annotations.
        /// </summary>
        public int GetCurrentEntryCount() {
            return _existingEntries.Count + _chunkMetadata.Count;
        }
        
        #endregion

        #region Consumer Loop (Background Thread)

        private void ConsumerLoop() {
            try {
                foreach (var job in _jobQueue.GetConsumingEnumerable()) {
                    switch (job) {
                        case FrameBatchJob batchJob:
                            ProcessFrameBatch(batchJob);
                            break;
                        case AudioChunkJob audioJob:
                            ProcessAudioChunk(audioJob);
                            break;
                        case MetadataJob metaJob:
                            ProcessMetadata(metaJob);
                            break;
                        case SyncJob syncJob:
                            syncJob.Tcs.SetResult(true);
                            break;
                    }
                }
            }
            catch (Exception e) {
                Debug.LogError($"[StreamingRecordingWriter] Consumer loop error: {e}");
            }
            finally {
                // Finalize file on the background thread
                try {
                    WriteIndexTable();
                    _binaryWriter.Flush();
                }
                catch (Exception e) {
                    Debug.LogError($"[StreamingRecordingWriter] Error writing index/footer: {e}");
                }
            }
        }

        private void ProcessFrameBatch(FrameBatchJob job) {
            byte[] bytes = job.Builder.SizedByteArray();
            long offset = _fileStream.Position;
            _binaryWriter.Write(bytes);

            ulong id = _idCounter++;
            _chunkMetadata.Enqueue((id, (ulong)offset, (uint)bytes.Length, ChunkType.FrameBatch));

            _pool.Release(job.Builder);
        }

        private void ProcessAudioChunk(AudioChunkJob job) {
            var fbb = new FlatBufferBuilder(job.OggData.Length + 256);
            var dataOffset = AudioChunk.CreateDataVector(fbb, job.OggData);
            var fileNameOffset = fbb.CreateString(job.FileName ?? "");

            AudioChunk.StartAudioChunk(fbb);
            AudioChunk.AddData(fbb, dataOffset);
            AudioChunk.AddTimestamp(fbb, job.Timestamp);
            AudioChunk.AddDurationSeconds(fbb, job.DurationSeconds);
            AudioChunk.AddFileName(fbb, fileNameOffset);
            var root = AudioChunk.EndAudioChunk(fbb);
            fbb.Finish(root.Value);

            byte[] bytes = fbb.SizedByteArray();
            long offset = _fileStream.Position;
            _binaryWriter.Write(bytes);

            ulong id = _idCounter++;
            _chunkMetadata.Enqueue((id, (ulong)offset, (uint)bytes.Length, ChunkType.Audio));
        }

        private void ProcessMetadata(MetadataJob job) {
            var fbb = new FlatBufferBuilder(4096);
            var metaOffset = VRRecordingWriter.CreateMetadata(fbb, job.Data);
            fbb.Finish(metaOffset.Value);

            byte[] bytes = fbb.SizedByteArray();
            long offset = _fileStream.Position;
            _binaryWriter.Write(bytes);

            ulong id = _idCounter++;
            _chunkMetadata.Enqueue((id, (ulong)offset, (uint)bytes.Length, ChunkType.Metadata));
        }

        #endregion

        #region Internal Helpers

        private void FlushCurrentBatch() {
            if (_currentBatchFrames.Count == 0) return;

            var framesVector = FrameBatch.CreateFramesVector(_currentBuilder, _currentBatchFrames.ToArray());
            FrameBatch.StartFrameBatch(_currentBuilder);
            FrameBatch.AddFrames(_currentBuilder, framesVector);
            var batchRoot = FrameBatch.EndFrameBatch(_currentBuilder);
            _currentBuilder.Finish(batchRoot.Value);

            _jobQueue.Add(new FrameBatchJob { Builder = _currentBuilder });
            _currentBuilder = null;
            _currentBatchFrames.Clear();
        }

        private void WriteHeader() {
            _binaryWriter.Write(Encoding.ASCII.GetBytes(FILE_IDENTIFIER));
            _binaryWriter.Write(VERSION);
            _binaryWriter.Write((long)0); // Index offset placeholder
        }

        private void WriteIndexTable() {
            var allEntries = new List<(ulong id, ulong offset, uint size, ChunkType type)>(_existingEntries);
            allEntries.AddRange(_chunkMetadata);

            var builder = new FlatBufferBuilder(1024 + allEntries.Count * 32);
            var entryOffsets = new Offset<IndexEntry>[allEntries.Count];

            for (int i = 0; i < allEntries.Count; i++) {
                var e = allEntries[i];
                entryOffsets[i] = IndexEntry.CreateIndexEntry(builder, e.id, e.offset, e.size, e.type);
            }

            var entriesVector = IndexTable.CreateEntriesVector(builder, entryOffsets);
            var indexOffset = IndexTable.CreateIndexTable(builder, entriesVector);
            builder.Finish(indexOffset.Value);

            byte[] indexBytes = builder.SizedByteArray();
            long indexLocation = _fileStream.Position;
            _binaryWriter.Write(indexBytes);

            // Patch header with index offset
            _fileStream.Position = _headerPosition + 8; // Skip magic(4) + version(4)
            _binaryWriter.Write(indexLocation);
            _fileStream.Position = _fileStream.Length; // Seek back to end
        }

        #endregion

        #region Dispose

        public async Task DisposeAsync() {
            if (_disposed) return;
            _disposed = true;

            // Flush any remaining frames
            if (_currentBatchFrames.Count > 0) {
                FlushCurrentBatch();
            } else if (_currentBuilder != null) {
                // Return unused builder to pool
                _pool.Release(_currentBuilder);
                _currentBuilder = null;
            }

            // Signal consumer to finish
            _jobQueue.CompleteAdding();
            
            // Wait for consumer to finish (which now includes writing the index table)
            await _consumerTask;

            _binaryWriter.Dispose();
            _fileStream.Dispose();
        }

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;

            // Flush any remaining frames
            if (_currentBatchFrames.Count > 0) {
                FlushCurrentBatch();
            } else if (_currentBuilder != null) {
                _pool.Release(_currentBuilder);
                _currentBuilder = null;
            }

            // Signal consumer to finish and wait synchronously (safe — no SynchronizationContext deadlock)
            _jobQueue.CompleteAdding();
            _consumerTask.Wait();

            _binaryWriter.Dispose();
            _fileStream.Dispose();
        }

        #endregion

        #region Job Types

        private interface IWriteJob { }

        private class FrameBatchJob : IWriteJob {
            public FlatBufferBuilder Builder;
        }

        private class AudioChunkJob : IWriteJob {
            public byte[] OggData;
            public float Timestamp;
            public float DurationSeconds;
            public string FileName;
        }

        private class MetadataJob : IWriteJob {
            public MotionData Data;
        }

        private class SyncJob : IWriteJob {
            public TaskCompletionSource<bool> Tcs;
        }

        #endregion
    }
}
