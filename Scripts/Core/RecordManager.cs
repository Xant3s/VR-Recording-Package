using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Core;
using VRRecorder.GestureRecording;
using VRRecorder.Bookmarks;
using VRRecorder.EventRecording;
using VRRecorder.ObjectRecording;
using UnityEngine;
using VRRecorder.AudioRecording;
using VRRecorder.Binary;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public enum OverwriteResolution {
        OverwriteExisting,
        KeepExisting
    }
    
    
    [RequireComponent(typeof(AudioRecorder))]
    [RequireComponent(typeof(BookmarkRecorder))]
    [RequireComponent(typeof(EventRecorder))]
    [RequireComponent(typeof(GestureRecorder))]
    [RequireComponent(typeof(ObjectRecorder))]
    public class RecordManager: MonoBehaviour {
        [SerializeField] private SavegameManagerAdapter savegameManager;

        public RecordingConfiguration RecordingConfiguration { get; private set; } = RecordingConfiguration.DefaultConfiguration;

        private GlobalStateMachine globalStateMachine;
        private AudioRecorder audioRecorder;
        private BookmarkRecorder bookmarkRecorder;
        private EventRecorder eventRecorder;
        private GestureRecorder gestureRecorder;
        private ObjectRecorder objectRecorder;
        
        private FixedFrameTime fixedFrameTime;
        private Metadata metadata = new();
        private readonly List<Recorder> activeRecorders = new();
        [Range(1, 144)] private const int framesPerSecond = 30;
        private float startTime;
        private float relativeStartTimestamp;    // For annotations, this is the timestamp in the original clip.
        private Frame currentFrame;
        private StreamingRecordingWriter streamingWriter;
        private string streamingFilePath;
        

        private void Awake() {
            globalStateMachine = FindObjectOfType<GlobalStateMachine>();
            audioRecorder = GetComponent<AudioRecorder>();
            bookmarkRecorder = FindObjectOfType<BookmarkRecorder>();
            eventRecorder = FindObjectOfType<EventRecorder>();
            gestureRecorder = GetComponent<GestureRecorder>();
            objectRecorder = GetComponent<ObjectRecorder>();
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(RecordFrame);
        }
        
        private void Start() {
            UpdateActiveReorders();
        }
        
        private void Update() {
            if(!globalStateMachine.IsRecording) return;
            fixedFrameTime.Update();
        }
        
        public void SetRecordingConfiguration(RecordingConfiguration newConfig) {
            RecordingConfiguration = newConfig;
            UpdateActiveReorders();
        }
        
        private void UpdateActiveReorders() {
            activeRecorders.Clear();
            if(RecordingConfiguration.recordAudio) activeRecorders.Add(audioRecorder);
            if(RecordingConfiguration.recordBookmarks) activeRecorders.Add(bookmarkRecorder);
            if(RecordingConfiguration.recordEvents) activeRecorders.Add(eventRecorder);
            if(RecordingConfiguration.recordGestures) activeRecorders.Add(gestureRecorder);
            if(RecordingConfiguration.recordObjects) activeRecorders.Add(objectRecorder);
        }

        public void ToggleAudioRecording() {
            var newConfig = RecordingConfiguration;
            newConfig.recordAudio = !RecordingConfiguration.recordAudio;
            SetRecordingConfiguration(newConfig);

            if(RecordingConfiguration.recordAudio)
                audioRecorder.StartRecording(metadata, streamingWriter, metadata.lastFrameTimestamp);
            else
                audioRecorder.StopRecording(metadata);
        }

        private int startIndexCount = 0;
        private Metadata existingMetadata;

        public void StartRecording(float startTimestamp = 0) {
            relativeStartTimestamp = startTimestamp;
            startTime = Time.time;
            metadata = new Metadata();
            if(savegameManager) metadata.savegameId = savegameManager.CreateSavegame();

            existingMetadata = null; // Reset
            
            // Determine if we are in an annotation mode where we should append to an existing file
            var isAnnotation = globalStateMachine.State is GlobalState.RecordingInsertion or GlobalState.RecordingCommentary;
            if(isAnnotation) {
                var replayManager = FindObjectOfType<ReplayManager>();
                var targetFile = replayManager.GetLoadedFilePath();
                if(File.Exists(targetFile)) {
                    streamingFilePath = targetFile;
                    
                    // Prepare for Append Mode by loading index (we don't load full metadata yet, just index to init writer)
                    long indexOffset;
                    var indexEntries = BinaryRecordingSerializer.ReadIndexTable(targetFile, out indexOffset);
                    
                    // Store existing metadata to update it later in StopRecording
                    existingMetadata = BinaryRecordingSerializer.ReadMetadataOnly(targetFile, indexEntries);
                    
                    if(existingMetadata != null) {
                        // Remove old metadata chunk from index so it doesn't get written back by Writer
                        indexEntries.RemoveAll(e => e.type == ChunkType.Metadata);
                        
                        var stream = new FileStream(targetFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                        stream.Seek(0, SeekOrigin.End);
                        
                        streamingWriter = new StreamingRecordingWriter(stream, indexEntries);
                        startIndexCount = streamingWriter.GetCurrentEntryCount();
                    }
                }
            }

            // Fallback to new file if not appending
            if(streamingWriter == null) {
                streamingFilePath = FileUtils.CreateStreamingFilePath();
                streamingWriter = new StreamingRecordingWriter(streamingFilePath);
                startIndexCount = 0;
            }

            foreach(var recorder in activeRecorders) {
                recorder.StartRecording(metadata, streamingWriter);
            }
        }
        
        public void RecordFrame() {
            if(IsFirstFrame) {
                startTime = Time.time;
                metadata.firstFrameTimestamp = 0;
            }
            
            var timestamp = Time.time - startTime;
            metadata.lastFrameTimestamp = timestamp;
            metadata.totalFrameCount++;
            
            currentFrame.ClearValues();

            foreach(var recorder in activeRecorders) {
                recorder.RecordFrame(metadata, ref currentFrame, timestamp);
            }

            if(streamingWriter != null) {
                streamingWriter.AddFrame(currentFrame);
            }
        }

        public async void StopRecording() {
            var recordingState = globalStateMachine.State;
            // Capture save strategy before any await — GlobalStateMachine changes
            // RecordingConfiguration to Default immediately after this call returns.
            var saveStrategy = RecordingConfiguration.saveStrategy;

            metadata.framesPerSecond = framesPerSecond;
            metadata.clipLengthInSeconds = metadata.totalFrameCount / (float)framesPerSecond;

            foreach(var recorder in activeRecorders) {
                recorder.StopRecording(metadata);
            }

            Annotation annotation = null;

            if(streamingWriter != null) {
                if (startIndexCount > 0 && existingMetadata != null) {
                    // Append Mode Finalization
                    annotation = await FinalizeAppendRecordingAsync(recordingState);
                } else {
                    // New Recording Finalization
                    streamingWriter.AddMetadata(metadata);
                    await streamingWriter.DisposeAsync();
                }

                streamingWriter = null;
            }

            saveStrategy(metadata, relativeStartTimestamp, streamingFilePath, annotation);
            streamingFilePath = null;
        }

        private async Task<Annotation> FinalizeAppendRecordingAsync(GlobalState state) {
            await streamingWriter.FlushAsync();

            var allEntries = streamingWriter.IndexEntries;
            var newChunkIds = new List<ulong>();
            for(int i = startIndexCount; i < allEntries.Count; i++) {
                newChunkIds.Add(allEntries[i].id);
            }

            var fileName = FileUtils.GenerateFileName(state);

            var newAnnotation = new Core.Annotation {
                timestamp = relativeStartTimestamp,
                durationInSeconds = metadata.clipLengthInSeconds,
                fileName = fileName, 
                chunkIds = newChunkIds
            };

            if (state == GlobalState.RecordingCommentary) {
                existingMetadata.commentaries.Add(newAnnotation);
            } else {
                existingMetadata.insertions.Add(newAnnotation);
            }
            
            streamingWriter.AddMetadata(existingMetadata);
            await streamingWriter.DisposeAsync();
            
            metadata.savegameId = fileName;
            
            return newAnnotation;
        }
        
        private bool IsFirstFrame => Mathf.Approximately(metadata.firstFrameTimestamp, -1);
    }

    
    public static partial class Extensions {
        public static void ClearValues(ref this Frame frame) {
            frame.timestamp = -1;
            frame.leftHand = null;
            frame.rightHand = null;
            frame.objects?.Clear();
            frame.events?.Clear();
        }
    }
}