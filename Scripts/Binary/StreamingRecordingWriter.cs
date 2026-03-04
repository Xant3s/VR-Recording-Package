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

        private readonly FileStream _fileStream;
        private readonly BinaryWriter _binaryWriter;
        private readonly ChunkPool _pool;
        private readonly BlockingCollection<IWriteJob> _jobQueue;
        private readonly ConcurrentQueue<(ulong id, ulong offset, uint size, ChunkType type)> _chunkMetadata;
        private readonly Task _consumerTask;
        private readonly List<(ulong id, ulong offset, uint size, ChunkType type)> _existingEntries;

        private FlatBufferBuilder _currentBuilder;
        private readonly List<Offset<VRRecorder.Binary.Frame>> _currentBatchFrames = new();
        private ulong _idCounter = 1;
        private bool _disposed;

        public IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> IndexEntries {
            get {
                var all = new List<(ulong id, ulong offset, uint size, ChunkType type)>(_existingEntries);
                all.AddRange(_chunkMetadata);
                return all;
            }
        }

        public StreamingRecordingWriter(string filePath) {
            _fileStream = new FileStream(filePath, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite);
            _binaryWriter = new BinaryWriter(_fileStream);
            _existingEntries = new List<(ulong, ulong, uint, ChunkType)>();
            
            WriteHeader();
            
            _pool = new ChunkPool(POOL_SIZE, TARGET_CHUNK_SIZE);
            _jobQueue = new BlockingCollection<IWriteJob>(POOL_SIZE);
            _chunkMetadata = new ConcurrentQueue<(ulong, ulong, uint, ChunkType)>();
            _currentBuilder = _pool.Acquire();
            _consumerTask = Task.Factory.StartNew(ConsumerLoop, TaskCreationOptions.LongRunning);
        }

        public StreamingRecordingWriter(FileStream existingStream, List<(ulong id, ulong offset, uint size, ChunkType type)> existingEntries) {
            _fileStream = existingStream;
            _binaryWriter = new BinaryWriter(_fileStream);
            _existingEntries = new List<(ulong, ulong, uint, ChunkType)>(existingEntries);
            
            foreach (var e in existingEntries) {
                if (e.id >= _idCounter) _idCounter = e.id + 1;
            }

            _pool = new ChunkPool(POOL_SIZE, TARGET_CHUNK_SIZE);
            _jobQueue = new BlockingCollection<IWriteJob>(POOL_SIZE);
            _chunkMetadata = new ConcurrentQueue<(ulong, ulong, uint, ChunkType)>();
            _currentBuilder = _pool.Acquire();
            _consumerTask = Task.Factory.StartNew(ConsumerLoop, TaskCreationOptions.LongRunning);
        }

        #region Producer API

        public void AddFrame(Core.Frame frame) {
            if (_currentBuilder == null) _currentBuilder = _pool.Acquire();
            
            var frameOffset = VRRecordingWriter.CreateFrame(_currentBuilder, frame);
            _currentBatchFrames.Add(frameOffset);

            if (_currentBatchFrames.Count >= FRAMES_PER_BATCH_LIMIT || _currentBuilder.Offset >= TARGET_CHUNK_SIZE) {
                FlushCurrentBatch();
            }
        }

        public void AddAudioChunk(byte[] oggData, float timestamp, float durationSeconds, string fileName) {
            var fbb = _pool.Acquire();
            var dataOffset = AudioChunk.CreateDataVector(fbb, oggData);
            var fileNameOffset = fbb.CreateString(fileName ?? "");
            AudioChunk.StartAudioChunk(fbb);
            AudioChunk.AddData(fbb, dataOffset);
            AudioChunk.AddTimestamp(fbb, timestamp);
            AudioChunk.AddDurationSeconds(fbb, durationSeconds);
            AudioChunk.AddFileName(fbb, fileNameOffset);
            fbb.Finish(AudioChunk.EndAudioChunk(fbb).Value);

            _jobQueue.Add(new ChunkJob { Builder = fbb, Type = ChunkType.Audio });
        }

        public void AddMetadata(Core.Metadata data) {
            var fbb = _pool.Acquire();
            fbb.Finish(VRRecordingWriter.CreateMetadata(fbb, data).Value);
            _jobQueue.Add(new ChunkJob { Builder = fbb, Type = ChunkType.Metadata });
        }

        public async Task FlushAsync() {
            var tcs = new TaskCompletionSource<bool>();
            FlushSync(tcs);
            await tcs.Task;
        }

        public void Flush() {
            var tcs = new TaskCompletionSource<bool>();
            FlushSync(tcs);
            tcs.Task.Wait();
        }

        private void FlushSync(TaskCompletionSource<bool> tcs) {
            FlushCurrentBatch();
            _jobQueue.Add(new SyncJob { Tcs = tcs });
        }

        public int GetCurrentEntryCount() => _existingEntries.Count + _chunkMetadata.Count;

        #endregion

        #region Consumer & IO

        private void ConsumerLoop() {
            try {
                foreach (var job in _jobQueue.GetConsumingEnumerable()) {
                    if (job is ChunkJob chunkJob) {
                        WriteChunkFromBuilder(chunkJob.Builder, chunkJob.Type);
                    } else if (job is SyncJob syncJob) {
                        syncJob.Tcs.SetResult(true);
                    }
                }
            } catch (Exception e) {
                Debug.LogError($"[StreamingRecordingWriter] Consumer loop error: {e}");
            } finally {
                FinalizeFile();
            }
        }

        private void FlushCurrentBatch() {
            if (_currentBatchFrames.Count == 0) return;
            
            FrameBatch.StartFramesVector(_currentBuilder, _currentBatchFrames.Count);
            for (int i = _currentBatchFrames.Count - 1; i >= 0; i--) {
                _currentBuilder.AddOffset(_currentBatchFrames[i].Value);
            }
            var framesVector = _currentBuilder.EndVector();
            
            FrameBatch.StartFrameBatch(_currentBuilder);
            FrameBatch.AddFrames(_currentBuilder, framesVector);
            _currentBuilder.Finish(FrameBatch.EndFrameBatch(_currentBuilder).Value);

            _jobQueue.Add(new ChunkJob { Builder = _currentBuilder, Type = ChunkType.FrameBatch });
            _currentBatchFrames.Clear();
            _currentBuilder = null;
        }

        private void WriteChunkFromBuilder(FlatBufferBuilder builder, ChunkType type) {
            byte[] bytes = builder.SizedByteArray();
            long offset = _fileStream.Position;
            _binaryWriter.Write(bytes);
            _chunkMetadata.Enqueue((_idCounter++, (ulong)offset, (uint)bytes.Length, type));
            _pool.Release(builder);
        }

        private void WriteHeader() {
            _binaryWriter.Write(Encoding.ASCII.GetBytes(FILE_IDENTIFIER));
            _binaryWriter.Write(VERSION);
            _binaryWriter.Write((long)0); // Placeholder for Index Offset
        }

        private void FinalizeFile() {
            try {
                var allEntries = new List<(ulong id, ulong offset, uint size, ChunkType type)>(_existingEntries);
                allEntries.AddRange(_chunkMetadata);
                var builder = new FlatBufferBuilder(1024 + allEntries.Count * 32);
                var entryOffsets = new Offset<IndexEntry>[allEntries.Count];
                for (int i = 0; i < allEntries.Count; i++) {
                    var e = allEntries[i];
                    entryOffsets[i] = IndexEntry.CreateIndexEntry(builder, e.id, e.offset, e.size, e.type);
                }
                var entriesVector = IndexTable.CreateEntriesVector(builder, entryOffsets);
                builder.Finish(IndexTable.CreateIndexTable(builder, entriesVector).Value);

                byte[] indexBytes = builder.SizedByteArray();
                long indexLocation = _fileStream.Position;
                _binaryWriter.Write(indexBytes);
                _fileStream.Position = 8; // magic(4) + version(4)
                _binaryWriter.Write(indexLocation);
                _binaryWriter.Flush();
            } catch (Exception e) {
                Debug.LogError($"[StreamingRecordingWriter] Finalize error: {e}");
            }
        }

        #endregion

        #region Disposal

        private void InitiateShutdown() {
            if (_disposed) return;
            _disposed = true;
            if (_currentBatchFrames.Count > 0) FlushCurrentBatch();
            else if (_currentBuilder != null) _pool.Release(_currentBuilder);
            _jobQueue.CompleteAdding();
        }

        public async Task DisposeAsync() {
            InitiateShutdown();
            await _consumerTask;
            _binaryWriter.Dispose();
            _fileStream.Dispose();
        }

        public void Dispose() {
            InitiateShutdown();
            _consumerTask.Wait();
            _binaryWriter.Dispose();
            _fileStream.Dispose();
        }

        #endregion

        private interface IWriteJob { }
        private class ChunkJob : IWriteJob { public FlatBufferBuilder Builder; public ChunkType Type; }
        private class SyncJob : IWriteJob { public TaskCompletionSource<bool> Tcs; }
    }
}
