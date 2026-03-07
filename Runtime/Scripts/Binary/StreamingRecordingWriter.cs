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
        private readonly BlockingCollection<WriteJob> jobQueue;
        private readonly List<(ulong id, ulong offset, uint size, ChunkType type)> allEntries;
        private readonly Task consumerTask;

        private FlatBufferBuilder currentBuilder;
        private readonly List<Offset<Frame>> currentBatchFrames = new();
        private ulong idCounter = 1;
        private bool disposed;

        public StreamingRecordingWriter(string filePath)
            : this(new FileStream(filePath, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite),null, true) {
        }

        public StreamingRecordingWriter(FileStream existingStream, List<(ulong id, ulong offset, uint size, ChunkType type)> existingEntries)
            : this(existingStream, existingEntries, true) {
        }

        private StreamingRecordingWriter(FileStream stream, List<(ulong id, ulong offset, uint size, ChunkType type)> existingEntries, bool _) {
            fileStream = stream;
            binaryWriter = new BinaryWriter(fileStream);

            if(existingEntries != null) {
                allEntries = new List<(ulong, ulong, uint, ChunkType)>(existingEntries);
                foreach(var e in existingEntries) {
                    if(e.id >= idCounter) idCounter = e.id + 1;
                }
            }
            else {
                allEntries = new List<(ulong, ulong, uint, ChunkType)>();
                WriteHeader();
            }

            pool = new ChunkPool(poolSize, targetChunkSize);
            jobQueue = new BlockingCollection<WriteJob>(poolSize);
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

            jobQueue.Add(new WriteJob(fbb, ChunkType.Audio));
        }

        public void AddMetadata(Core.Metadata data) {
            var fbb = pool.Acquire();
            fbb.Finish(VRRecordingWriter.CreateMetadata(fbb, data).Value);
            jobQueue.Add(new WriteJob(fbb, ChunkType.Metadata));
        }

        public async Task FlushAsync() {
            FlushCurrentBatch();
            var tcs = new TaskCompletionSource<bool>();
            jobQueue.Add(new WriteJob(tcs));
            await tcs.Task;
        }

        public int GetCurrentEntryCount() => allEntries.Count;

        public IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> GetAllIndexEntries() {
            return allEntries;
        }

        #endregion

        #region Consumer & IO

        private void ConsumerLoop() {
            try {
                foreach(var job in jobQueue.GetConsumingEnumerable()) {
                    if(job.IsSync) {
                        job.tcs.SetResult(true);
                    }
                    else {
                        WriteChunkFromBuilder(job.builder, job.type);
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

            jobQueue.Add(new WriteJob(currentBuilder, ChunkType.FrameBatch));
            currentBatchFrames.Clear();
            currentBuilder = null;
        }

        private void WriteChunkFromBuilder(FlatBufferBuilder builder, ChunkType type) {
            var bytes = builder.SizedByteArray();
            var offset = fileStream.Position;
            binaryWriter.Write(bytes);
            allEntries.Add((idCounter++, (ulong)offset, (uint)bytes.Length, type));
            pool.Release(builder);
        }

        private void WriteHeader() {
            binaryWriter.Write(Encoding.ASCII.GetBytes(BinaryFormatConstants.fileIdentifier));
            binaryWriter.Write(BinaryFormatConstants.version);
            binaryWriter.Write((long)0); // Placeholder for Index Offset
        }

        private void FinalizeFile() {
            try {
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

        private readonly struct WriteJob {
            public readonly FlatBufferBuilder builder;
            public readonly ChunkType type;
            public readonly TaskCompletionSource<bool> tcs;

            public bool IsSync => tcs != null;

            public WriteJob(FlatBufferBuilder builder, ChunkType type) {
                this.builder = builder;
                this.type = type;
                tcs = null;
            }

            public WriteJob(TaskCompletionSource<bool> tcs) {
                builder = null;
                type = default;
                this.tcs = tcs;
            }
        }
    }
}