using System;
using System.Collections.Generic;
using System.IO;
using Core;
using Newtonsoft.Json;
using VRRecorder.GestureRecording;
using VRRecorder.Bookmarks;
using VRRecorder.EventRecording;
using VRRecorder.ObjectRecording;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using VRRecorder.AudioRecording;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class RecordManager: MonoBehaviour, CanRecord {
        [SerializeField] private SavegameManagerAdapter savegameManager;
        [SerializeField] private GestureRecorder gestureRecorder;
        [SerializeField] private ObjectRecorder objectRecorder;
        [SerializeField] private AudioRecorder audioRecorder;
        [SerializeField] private RecordingIndicatorUI recordingIndicatorUI;
        
        [Range(1, 144)] public int framesPerSecond = 30;

        public RecordingConfiguration RecordingConfiguration {
            get => recordingConfiguration;
            set {
                recordingConfiguration = value;
                UpdateActiveReorders();
            }
        }

        public UnityEvent OnStartRecording { get; } = new();
        public UnityEvent OnStopRecording { get; } = new();
        public UnityEvent OnBlockedStartRecording { get; } = new();
        public RecordingState State { get; private set; } = RecordingState.Idle;

        private ReplayManager replayManager;
        private ReplayUI replayUI;
        private FixedFrameTime fixedFrameTime;
        private EventRecorder eventRecorder;
        private BookmarkRecorder bookmarkRecorder;
        private MotionData motionData = new();
        private RecordingConfiguration recordingConfiguration = RecordingConfiguration.DefaultConfiguration;
        private readonly List<Recorder> activeRecorders = new();
        private float startTime;


        private void Awake() {
            replayManager = FindObjectOfType<ReplayManager>();
            replayUI = FindObjectOfType<ReplayUI>();
            eventRecorder = FindObjectOfType<EventRecorder>();
            bookmarkRecorder = FindObjectOfType<BookmarkRecorder>();
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(RecordFrame);
        }
        
        private void Start() {
            replayManager.OnEnableReplayMode.AddListener(_ => {
                if(State == RecordingState.Recording) StopRecording();
                State = RecordingState.Blocked;
                recordingIndicatorUI?.OnEnableReplayMode();
            });
            replayManager.OnDisableReplayMode.AddListener(_ => {
                State = RecordingState.Idle;
                recordingIndicatorUI?.OnDisableReplayMode();
            });
            
            UpdateActiveReorders();
        }
        
        private void Update() {
            if(State != RecordingState.Recording) return;
            fixedFrameTime.Update();
        }
        
        private void UpdateActiveReorders() {
            activeRecorders.Clear();
            if(recordingConfiguration.recordBookmarks) activeRecorders.Add(bookmarkRecorder);
            if(recordingConfiguration.recordEvents) activeRecorders.Add(eventRecorder);
            if(recordingConfiguration.recordGestures) activeRecorders.Add(gestureRecorder);
            if(recordingConfiguration.recordObjects) activeRecorders.Add(objectRecorder);
        }

        public void TempPlayBlockedRecording() {
            recordingIndicatorUI.OnBlockRecording();
            OnBlockedStartRecording?.Invoke();
        }

        public void TempStartAudioRecording() {
            audioRecorder.StartRecording();
        }

        public void TempToggleAudioRecording() {
            recordingConfiguration.recordAudio = !recordingConfiguration.recordAudio;
            if(audioRecorder.State == RecordingState.Recording) audioRecorder.StopRecordingAndSave();
            else audioRecorder.StartRecording();
        }
        
        public void SetIsBlocked(bool isBlocked) {
            State = isBlocked ? RecordingState.Blocked : RecordingState.Idle;
        }

        public void StartRecording() {
            State = RecordingState.Recording;
            recordingIndicatorUI?.OnStartRecording();
            startTime = Time.time;
            motionData = new MotionData();
            if(audioRecorder) audioRecorder.SetIsBlocked(false);
            if(savegameManager) motionData.savegameId = savegameManager.CreateSavegame();
            OnStartRecording?.Invoke();
            
            if(recordingConfiguration.recordAudio) audioRecorder.StartRecording();
            foreach(var recorder in activeRecorders) {
                recorder.StartRecording(motionData);
            }
        }

        public void StopRecording() {
            State = RecordingState.Idle;

            recordingIndicatorUI?.OnStopRecording();
            if(audioRecorder) {
                if(audioRecorder.State == RecordingState.Recording) audioRecorder.StopRecordingAndSave();
                audioRecorder.SetIsBlocked(true);
            }
            
            motionData.framesPerSecond = framesPerSecond;
            motionData.clipLengthInSeconds = Time.time - startTime;
            if(audioRecorder) {
                var availableTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);
                audioRecorder.CollectAudioRecordings(motionData, availableTimestamps, startTime);
            }
            
            foreach(var recorder in activeRecorders) {
                recorder.StopRecording(motionData);
            }
            
            SaveRecording();
            
            replayUI?.PopulateReplayClipDropdown();
            OnStopRecording?.Invoke();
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
        
        public void SaveRecording() {
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
            var lastLoadedScene = SceneManager.GetSceneAt(SceneManager.sceneCount - 1);
            var currentSceneName = lastLoadedScene.name.Replace(' ', '_');
            var fileName = $"{currentSceneName}_{timestamp}.json";
            SaveRecording(motionData, fileName);
            FileUtils.SaveToRecFile(motionData, fileName);
        }
        
        public static void SaveRecording(MotionData motionData, string fileName) {
            var json = JsonConvert.SerializeObject(motionData, new JsonSerializerSettings {
                Formatting = Formatting.Indented,
                ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
                Converters = new List<JsonConverter>{ new Vector3JsonConverter(), new QuaternionJsonConverter() }
            });
            var folderPath = FileUtils.GetRecordingsPath();
            Directory.CreateDirectory(folderPath);  // Ensure the directory exists (CreateDirectory does nothing if it already exists)
            var filePath = Path.Combine(folderPath, fileName);
            File.WriteAllText(filePath, json);
        }
    }
}