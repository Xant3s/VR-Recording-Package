using System.Collections.Generic;
using Core;
using VRRecorder.GestureRecording;
using VRRecorder.Bookmarks;
using VRRecorder.EventRecording;
using VRRecorder.ObjectRecording;
using UnityEngine;
using VRRecorder.AudioRecording;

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
        
        // TODO: from insertion/commentary recording
        private float startTimeInReplayClip;    // For annotations, this is the timestamp in the original clip.
        private ReplayManager replayManager;


        private void Awake() {
            globalStateMachine = FindObjectOfType<GlobalStateMachine>();
            audioRecorder = GetComponent<AudioRecorder>();
            bookmarkRecorder = FindObjectOfType<BookmarkRecorder>();
            eventRecorder = FindObjectOfType<EventRecorder>();
            gestureRecorder = GetComponent<GestureRecorder>();
            objectRecorder = GetComponent<ObjectRecorder>();
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(RecordFrame);
            
            // TODO: from insertion/commentary recording
            replayManager = FindObjectOfType<ReplayManager>();
        }
        
        private void Start() {
            UpdateActiveReorders();
        }
        
        private void Update() {
            if(globalStateMachine.State != GlobalState.Recording) return;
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

        public void TempToggleAudioRecording() {
            var newConfig = RecordingConfiguration;
            newConfig.recordAudio = !RecordingConfiguration.recordAudio;
            SetRecordingConfiguration(newConfig);

            if(RecordingConfiguration.recordAudio)
                audioRecorder.StartRecording(motionData, motionData.lastFrameTimestamp);
            else
                audioRecorder.StopRecording(motionData);
        }

        public void StartRecording() {
            startTime = Time.time;
            motionData = new MotionData();
            if(savegameManager) motionData.savegameId = savegameManager.CreateSavegame();
            
            foreach(var recorder in activeRecorders) {
                recorder.StartRecording(motionData);
            }
            
            // TODO: from insertion/commentary recording
            if(GlobalStateMachine.Instance.State is GlobalState.RecordingInsertion or GlobalState.RecordingCommentary) {
                Debug.Log("record insertion or commentary");
                startTimeInReplayClip = replayManager.ReplayTimeInSeconds;
            }
        }
        
        public void RecordFrame() {
            var timestamp = Time.time - startTime;
            if(Mathf.Approximately(motionData.firstFrameTimestamp, -1)) motionData.firstFrameTimestamp = timestamp;
            motionData.lastFrameTimestamp = timestamp;
            motionData.totalFrameCount++;
            
            foreach(var recorder in activeRecorders) {
                recorder.RecordFrame(motionData, timestamp);
            }
        }

        public void StopRecording() {
            motionData.framesPerSecond = framesPerSecond;
            motionData.clipLengthInSeconds = Time.time - startTime;

            foreach(var recorder in activeRecorders) {
                recorder.StopRecording(motionData);
            }
            
            RecordingConfiguration.saveStrategy(motionData, startTimeInReplayClip);
        }
    }
}