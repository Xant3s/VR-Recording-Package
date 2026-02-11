using System.Collections.Generic;
using System.IO;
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
        private MotionData motionData = new();
        private readonly List<Recorder> activeRecorders = new();
        [Range(1, 144)] private const int framesPerSecond = 30;
        private float startTime;
        private float relativeStartTimestamp;    // For annotations, this is the timestamp in the original clip.
        
        // Streaming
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
                audioRecorder.StartRecording(motionData, motionData.lastFrameTimestamp);
            else
                audioRecorder.StopRecording(motionData);
        }

        public void StartRecording(float startTimestamp = 0) {
            relativeStartTimestamp = startTimestamp;
            startTime = Time.time;
            motionData = new MotionData();
            if(savegameManager) motionData.savegameId = savegameManager.CreateSavegame();

            // Create streaming writer
            streamingFilePath = FileUtils.CreateStreamingFilePath();
            streamingWriter = new StreamingRecordingWriter(streamingFilePath);

            foreach(var recorder in activeRecorders) {
                recorder.StartRecording(motionData, streamingWriter);
            }
        }
        
        public void RecordFrame() {
            var timestamp = Time.time - startTime;
            if(Mathf.Approximately(motionData.firstFrameTimestamp, -1)) motionData.firstFrameTimestamp = timestamp;
            motionData.lastFrameTimestamp = timestamp;
            motionData.totalFrameCount++;
            
            var frame = new Frame { timestamp = timestamp };
            
            foreach(var recorder in activeRecorders) {
                recorder.RecordFrame(motionData, frame, timestamp);
            }
            
            motionData.frames.Add(frame);
            
            // Stream frame to binary file
            if(streamingWriter != null) {
                streamingWriter.AddFrame(frame);
            }
        }

        public void StopRecording() {
            motionData.framesPerSecond = framesPerSecond;
            motionData.clipLengthInSeconds = Time.time - startTime;

            foreach(var recorder in activeRecorders) {
                recorder.StopRecording(motionData);
            }
            
            motionData.BuildArraysFromFrames();

            // Finalize streaming: write metadata and close
            if(streamingWriter != null) {
                streamingWriter.AddMetadata(motionData);
                streamingWriter.Dispose();
                
                Debug.Log($"[StreamingRecordingWriter] Recording complete. Blocked time: {streamingWriter.BlockedTimeMicroseconds / 1000.0:F3}ms");
                streamingWriter = null;
            }
            
            RecordingConfiguration.saveStrategy(motionData, relativeStartTimestamp, streamingFilePath);
            streamingFilePath = null;
        }
    }
}