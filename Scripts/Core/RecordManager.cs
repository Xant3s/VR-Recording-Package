using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using VRRecorder.GestureRecording;
using VRRecorder.Bookmarks;
using VRRecorder.EventRecording;
using VRRecorder.ObjectRecording;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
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
        [SerializeField] private InputActionProperty recordButton;
        [SerializeField] private InputActionProperty toggleAudioRecordingButton;
        
        [Range(1, 144)] public int framesPerSecond = 30;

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
            recordButton.action.Enable();
            recordButton.action.performed += _ => {
                if(State == RecordingState.Blocked) {
                    recordingIndicatorUI.OnBlockRecording();
                    OnBlockedStartRecording?.Invoke();
                    return;
                }
                ToggleRecording();
            };
            toggleAudioRecordingButton.action.Enable();
            toggleAudioRecordingButton.action.performed += _ => {
                if(State != RecordingState.Recording && !replayManager.ReplayModeEnabled) {
                    if(State == RecordingState.Blocked) {
                        recordingIndicatorUI.OnBlockRecording();
                        OnBlockedStartRecording?.Invoke();
                        return;
                    }
                    ToggleRecording();
                    audioRecorder.StartRecording();
                    return;
                }

                if(audioRecorder.State == RecordingState.Recording) audioRecorder.StopRecordingAndSave();
                else if(audioRecorder.State == RecordingState.Idle) audioRecorder.StartRecording();
            };
            replayManager.OnEnableReplayMode.AddListener(_ => {
                if(State == RecordingState.Recording) StopRecording();
                State = RecordingState.Blocked;
                recordingIndicatorUI?.OnEnableReplayMode();
            });
            replayManager.OnDisableReplayMode.AddListener(_ => {
                State = RecordingState.Idle;
                recordingIndicatorUI?.OnDisableReplayMode();
            });
        }
        
        private void Update() {
            if(State != RecordingState.Recording) return;
            fixedFrameTime.Update();
        }
        
        private void ToggleRecording() {
            if(State == RecordingState.Blocked) {
                recordingIndicatorUI.OnBlockRecording();
                OnBlockedStartRecording?.Invoke();
                return;
            }
            State = State == RecordingState.Recording ? RecordingState.Idle : RecordingState.Recording;
            if(State == RecordingState.Recording) StartRecording();
            else StopRecording();
        }
        
        public void SetIsBlocked(bool isBlocked) {
            State = isBlocked ? RecordingState.Blocked : RecordingState.Idle;
        }

        public void StartRecording() {
            if(State == RecordingState.Blocked) {
                recordingIndicatorUI.OnBlockRecording();
                OnBlockedStartRecording?.Invoke();
                return;
            }
            recordingIndicatorUI?.OnStartRecording();
            startTime = Time.time;
            motionData = new MotionData();
            if(objectRecorder) objectRecorder.StartRecording(motionData);
            if(audioRecorder) audioRecorder.SetIsBlocked(false);
            if(savegameManager) motionData.savegameId = savegameManager.CreateSavegame();
            OnStartRecording?.Invoke();
        }

        public void StopRecording() {
            if(State == RecordingState.Blocked) return;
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
            
            ObjectRecorder.DeduplicateTrajectories(motionData);
            SaveRecording();
            
            replayUI?.PopulateReplayClipDropdown();
            OnStopRecording?.Invoke();
        }

        public void RecordFrame() {
            var timestamp = Time.time - startTime;
            if(Mathf.Approximately(motionData.firstFrameTimestamp, -1)) motionData.firstFrameTimestamp = timestamp;
            motionData.lastFrameTimestamp = timestamp;
            motionData.totalFrameCount++;
            gestureRecorder?.RecordFrame(motionData, timestamp);
            objectRecorder?.RecordFrame(motionData, timestamp);
            eventRecorder?.CollectEvents(motionData, timestamp);
            bookmarkRecorder?.CollectBookmarks(motionData, timestamp);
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