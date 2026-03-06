using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Google.FlatBuffers;
using UnityEngine;

namespace VRRecorder.Binary {
    /// <summary>
    /// Streaming binary recording writer using a producer-consumer pattern.
    /// The producer (main thread) serializes frames into pooled FlatBufferBuilders
    /// and queues them. The consumer (background thread) writes them to a FileStream.
    /// Supports both new recordings and append mode for annotations.
    /// </summary>
    public class StreamingRecordingWriter : IDisposable {
        private const int targetChunkSize = 128 * 1024; // 128KB
        private const int framesPerBatchLimit = 100;
        private const int poolSize = 8;

        private readonly FileStream fileStream;
        private readonly BinaryWriter binaryWriter;
        private readonly ChunkPool pool;
        private readonly BlockingCollection<IWriteJob> jobQueue;
        private readonly ConcurrentQueue<(ulong id, ulong offset, uint size, ChunkType type)> chunkMetadata;
        private readonly Task consumerTask;
        private readonly List<(ulong id, ulong offset, uint size, ChunkType type)> existingEntries;

        private FlatBufferBuilder currentBuilder;
        private readonly List<Offset<Frame>> currentBatchFrames = new();
        private ulong idCounter = 1;
        private bool disposed;

        public IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> IndexEntries {
            get {
                var all = new List<(ulong id, ulong offset, uint size, ChunkType type)>(existingEntries);
                all.AddRange(chunkMetadata);
                return all;
            }
        }

        public StreamingRecordingWriter(string filePath) {
            fileStream = new FileStream(filePath, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite);
            binaryWriter = new BinaryWriter(fileStream);
            existingEntries = new List<(ulong, ulong, uint, ChunkType)>();

            WriteHeader();

            pool = new ChunkPool(poolSize, targetChunkSize);
            jobQueue = new BlockingCollection<IWriteJob>(poolSize);
            chunkMetadata = new ConcurrentQueue<(ulong, ulong, uint, ChunkType)>();
            currentBuilder = pool.Acquire();
            consumerTask = Task.Factory.StartNew(ConsumerLoop, TaskCreationOptions.LongRunning);
        }

        public StreamingRecordingWriter(FileStream existingStream,
            List<(ulong id, ulong offset, uint size, ChunkType type)> existingEntries) {
            fileStream = existingStream;
            binaryWriter = new BinaryWriter(fileStream);
            this.existingEntries = new List<(ulong, ulong, uint, ChunkType)>(existingEntries);

            foreach(var e in existingEntries) {
                if(e.id >= idCounter) idCounter = e.id + 1;
            }

            pool = new ChunkPool(poolSize, targetChunkSize);
            jobQueue = new BlockingCollection<IWriteJob>(poolSize);
            chunkMetadata = new ConcurrentQueue<(ulong, ulong, uint, ChunkType)>();
            currentBuilder = pool.Acquire();
            consumerTask = Task.Factory.StartNew(ConsumerLoop, TaskCreationOptions.LongRunning);
        }

        #region Producer API

        public void AddFrame(Core.Frame frame) {
            if(currentBuilder == null) currentBuilder = pool.Acquire();

            if(currentBatchFrames.Count == 0) frame.isKeyframe = true;

            var frameOffset = VRRecordingWriter.CreateFrame(currentBuilder, frame);
            currentBatchFrames.Add(frameOffset);

            if(currentBatchFrames.Count >= framesPerBatchLimit || currentBuilder.Offset >= targetChunkSize) {
                FlushCurrentBatch();
            }
        }

        public void AddAudioChunk(byte[] oggData, float timestamp, float durationSeconds, string fileName) {
            var fbb = pool.Acquire();
            var dataOffset = AudioChunk.CreateDataVector(fbb, oggData);
            var fileNameOffset = fbb.CreateString(fileName ?? "");
            AudioChunk.StartAudioChunk(fbb);
            AudioChunk.AddData(fbb, dataOffset);
            AudioChunk.AddTimestamp(fbb, timestamp);
            AudioChunk.AddDurationSeconds(fbb, durationSeconds);
            AudioChunk.AddFileName(fbb, fileNameOffset);
            fbb.Finish(AudioChunk.EndAudioChunk(fbb).Value);

            jobQueue.Add(new ChunkJob { builder = fbb, type = ChunkType.Audio });
        }

        public void AddMetadata(Core.Metadata data) {
            var fbb = pool.Acquire();
            fbb.Finish(VRRecordingWriter.CreateMetadata(fbb, data).Value);
            jobQueue.Add(new ChunkJob { builder = fbb, type = ChunkType.Metadata });
        }

        public async Task FlushAsync() {
            var tcs = new TaskCompletionSource<bool>();
            FlushSync(tcs);
            await tcs.Task;
        }

        private void FlushSync(TaskCompletionSource<bool> tcs) {
            FlushCurrentBatch();
            jobQueue.Add(new SyncJob { tcs = tcs });
        }

        public int GetCurrentEntryCount() => existingEntries.Count + chunkMetadata.Count;

        #endregion

        #region Consumer & IO

        private void ConsumerLoop() {
            try {
                foreach(var job in jobQueue.GetConsumingEnumerable()) {
                    if(job is ChunkJob chunkJob) {
                        WriteChunkFromBuilder(chunkJob.builder, chunkJob.type);
                    }
                    else if(job is SyncJob syncJob) {
                        syncJob.tcs.SetResult(true);
                    }
                }
            }
            catch(Exception e) {
                Debug.LogError($"[StreamingRecordingWriter] Consumer loop error: {e}");
            }
            finally {
                FinalizeFile();
            }
        }

        private void FlushCurrentBatch() {
            if(currentBatchFrames.Count == 0) return;

            FrameBatch.StartFramesVector(currentBuilder, currentBatchFrames.Count);
            for(var i = currentBatchFrames.Count - 1; i >= 0; i--) {
                currentBuilder.AddOffset(currentBatchFrames[i].Value);
            }

            var framesVector = currentBuilder.EndVector();

            FrameBatch.StartFrameBatch(currentBuilder);
            FrameBatch.AddFrames(currentBuilder, framesVector);
            currentBuilder.Finish(FrameBatch.EndFrameBatch(currentBuilder).Value);

            jobQueue.Add(new ChunkJob { builder = currentBuilder, type = ChunkType.FrameBatch });
            currentBatchFrames.Clear();
            currentBuilder = null;
        }

        private void WriteChunkFromBuilder(FlatBufferBuilder builder, ChunkType type) {
            var bytes = builder.SizedByteArray();
            var offset = fileStream.Position;
            binaryWriter.Write(bytes);
            chunkMetadata.Enqueue((idCounter++, (ulong)offset, (uint)bytes.Length, type));
            pool.Release(builder);
        }

        private void WriteHeader() {
            binaryWriter.Write(Encoding.ASCII.GetBytes(BinaryFormatConstants.fileIdentifier));
            binaryWriter.Write(BinaryFormatConstants.version);
            binaryWriter.Write((long)0); // Placeholder for Index Offset
        }

        private void FinalizeFile() {
            try {
                var allEntries = new List<(ulong id, ulong offset, uint size, ChunkType type)>(existingEntries);
                allEntries.AddRange(chunkMetadata);
                var builder = new FlatBufferBuilder(1024 + allEntries.Count * 32);
                var entryOffsets = new Offset<IndexEntry>[allEntries.Count];
                for(var i = 0; i < allEntries.Count; i++) {
                    var e = allEntries[i];
                    entryOffsets[i] = IndexEntry.CreateIndexEntry(builder, e.id, e.offset, e.size, e.type);
                }

                var entriesVector = IndexTable.CreateEntriesVector(builder, entryOffsets);
                builder.Finish(IndexTable.CreateIndexTable(builder, entriesVector).Value);

                var indexBytes = builder.SizedByteArray();
                var indexLocation = fileStream.Position;
                binaryWriter.Write(indexBytes);
                fileStream.Position = 8; // magic(4) + version(4)
                binaryWriter.Write(indexLocation);
                binaryWriter.Flush();
            }
            catch(Exception e) {
                Debug.LogError($"[StreamingRecordingWriter] Finalize error: {e}");
            }
        }

        #endregion

        #region Disposal

        private void InitiateShutdown() {
            if(disposed) return;
            disposed = true;
            if(currentBatchFrames.Count > 0) FlushCurrentBatch();
            else if(currentBuilder != null) pool.Release(currentBuilder);
            jobQueue.CompleteAdding();
        }

        public async Task DisposeAsync() {
            InitiateShutdown();
            await consumerTask;
            binaryWriter.Dispose();
            fileStream.Dispose();
        }

        public void Dispose() {
            InitiateShutdown();
            consumerTask.Wait();
            binaryWriter.Dispose();
            fileStream.Dispose();
        }

        #endregion

        private interface IWriteJob {
        }

        private class ChunkJob : IWriteJob {
            public FlatBufferBuilder builder;
            public ChunkType type;
        }

        private class SyncJob : IWriteJob {
            public TaskCompletionSource<bool> tcs;
        }
    }
}