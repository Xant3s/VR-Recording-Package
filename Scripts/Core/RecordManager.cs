using System.Collections.Generic;
using System.IO;
using System.Linq;
using Core;
using UnityEngine;
using VRRecorder.AudioRecording;
using VRRecorder.Binary;
using VRRecorder.Bookmarks;
using VRRecorder.EventRecording;
using VRRecorder.GestureRecording;
using VRRecorder.ObjectRecording;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public enum OverwriteResolution {
        OverwriteExisting,
        KeepExisting
    }

    /// <summary>
    /// Manages the recording lifecycle and coordinates multiple recorders.
    /// </summary>
    public class RecordManager : MonoBehaviour {
        [SerializeField] private SavegameManagerAdapter savegameManager;
        public RecordingConfiguration RecordingConfiguration { get; private set; } = RecordingConfiguration.DefaultConfiguration;
        private const int framesPerSecond = 30;
        private GlobalStateMachine globalStateMachine;
        private List<Recorder> allRecorders = new();
        private readonly List<Recorder> activeRecorders = new();
        private FixedFrameTime fixedFrameTime;
        private RecordingSession currentSession;

        
        private void Awake() {
            globalStateMachine = FindObjectOfType<GlobalStateMachine>();
            allRecorders = GetComponentsInChildren<Recorder>(true).ToList();
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(RecordFrame);
        }

        private void Start() {
            UpdateActiveRecorders();
        }

        private void Update() {
            if(!globalStateMachine.IsRecording) return;
            fixedFrameTime.Update();
        }

        public void SetRecordingConfiguration(RecordingConfiguration newConfig) {
            RecordingConfiguration = newConfig;
            UpdateActiveRecorders();
        }

        private void UpdateActiveRecorders() {
            activeRecorders.Clear();
            foreach(var recorder in allRecorders) {
                if(ShouldRecord(recorder)) 
                    activeRecorders.Add(recorder);
            }
        }

        private bool ShouldRecord(Recorder recorder) {
            return recorder switch {
                AudioRecorder => RecordingConfiguration.recordAudio,
                BookmarkRecorder => RecordingConfiguration.recordBookmarks,
                EventRecorder => RecordingConfiguration.recordEvents,
                GestureRecorder => RecordingConfiguration.recordGestures,
                ObjectRecorder => RecordingConfiguration.recordObjects,
                _ => true
            };
        }

        public void ToggleAudioRecording() {
            var newConfig = RecordingConfiguration;
            newConfig.recordAudio = !RecordingConfiguration.recordAudio;
            SetRecordingConfiguration(newConfig);

            var audioRecorder = allRecorders.OfType<AudioRecorder>().FirstOrDefault();
            if(audioRecorder == null) return;

            if(RecordingConfiguration.recordAudio && currentSession != null)
                audioRecorder.StartRecording(currentSession.Metadata, currentSession.Writer, currentSession.Metadata.lastFrameTimestamp);
            else if (currentSession != null)
                audioRecorder.StopRecording(currentSession.Metadata);
        }

        public void StartRecording(float startTimestamp = 0) {
            var isAnnotation = globalStateMachine.State is GlobalState.RecordingInsertion 
                                                        or GlobalState.RecordingCommentary;
            
            StreamingRecordingWriter writer = null;
            Metadata existingMetadata = null;
            string filePath = null;

            if(isAnnotation) {
                var replayManager = FindObjectOfType<ReplayManager>();
                var targetFile = replayManager.GetLoadedFilePath();
                if(File.Exists(targetFile)) {
                    filePath = targetFile;
                    var indexEntries = BinaryRecordingSerializer.ReadIndexTable(targetFile, out _);
                    existingMetadata = BinaryRecordingSerializer.ReadMetadataOnly(targetFile, indexEntries);

                    if(existingMetadata != null) {
                        indexEntries.RemoveAll(e => e.type == ChunkType.Metadata);
                        var stream = new FileStream(targetFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                        stream.Seek(0, SeekOrigin.End);
                        writer = new StreamingRecordingWriter(stream, indexEntries);
                    }
                }
            }

            if(writer == null) {
                filePath = FileUtils.CreateStreamingFilePath();
                writer = new StreamingRecordingWriter(filePath);
            }

            currentSession = new RecordingSession(filePath, writer, startTimestamp, framesPerSecond, existingMetadata);
            
            if(savegameManager) currentSession.Metadata.savegameId = savegameManager.CreateSavegame();

            foreach(var recorder in activeRecorders) {
                recorder.StartRecording(currentSession.Metadata, currentSession.Writer);
            }
        }

        public void RecordFrame() {
            currentSession?.RecordFrame(activeRecorders);
        }

        public async void StopRecording() {
            var recordingState = globalStateMachine.State;
            var saveStrategy = RecordingConfiguration.saveStrategy;

            if (currentSession != null) {
                var annotation = await currentSession.StopAsync(activeRecorders, recordingState);
                
                var sessionMetadata = currentSession.Metadata;
                var sessionPath = currentSession.FilePath;
                var sessionRelativeTimestamp = currentSession.RelativeStartTimestamp;

                saveStrategy(sessionMetadata, sessionRelativeTimestamp, sessionPath, annotation);
                currentSession = null;
            }
        }
    }
}