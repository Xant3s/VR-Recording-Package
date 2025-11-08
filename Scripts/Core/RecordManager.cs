using System;
using System.Collections.Generic;
using Core;
using Newtonsoft.Json;
using VRRecorder.GestureRecording;
using VRRecorder.Bookmarks;
using VRRecorder.EventRecording;
using VRRecorder.ObjectRecording;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using VRRecorder.AudioRecording;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class RecordManager: MonoBehaviour {
        [SerializeField] private SavegameManagerAdapter savegameManager;
        [SerializeField] private GestureRecorder gestureRecorder;
        [SerializeField] private ObjectRecorder objectRecorder;
        [SerializeField] private AudioRecorder audioRecorder;
        
        // TODO: from insertion recording
        [SerializeField] private ActionBasedController[] XRInteractionControllers;
        private RecordingIconSwitcher recordingIconSwitcher;
        private AudioSource originalAudioSource;
        private float startTimeInReplayClip;
        private ReplayManager replayManager;

        public RecordingConfiguration RecordingConfiguration { get; private set; } = RecordingConfiguration.DefaultConfiguration;

        private GlobalStateMachine globalStateMachine;
        private EventRecorder eventRecorder;
        private BookmarkRecorder bookmarkRecorder;
        private FixedFrameTime fixedFrameTime;
        private MotionData motionData = new();
        private readonly List<Recorder> activeRecorders = new();
        [Range(1, 144)] private const int framesPerSecond = 30;
        private float startTime;


        private void Awake() {
            globalStateMachine = FindObjectOfType<GlobalStateMachine>();
            eventRecorder = FindObjectOfType<EventRecorder>();
            bookmarkRecorder = FindObjectOfType<BookmarkRecorder>();
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(RecordFrame);
            
            // TODO: from insertion recording
            recordingIconSwitcher = FindObjectOfType<RecordingIconSwitcher>();
            replayManager = FindObjectOfType<ReplayManager>();
            originalAudioSource = replayManager.GetComponent<AudioSource>();
        }
        
        private void Start() {
            UpdateActiveReorders();
        }
        
        private void Update() {
            if(globalStateMachine.State != GlobalState.Recording) return;
            fixedFrameTime.Update();
        }
        
        public void SetRecordingConfiguration(RecordingConfiguration newConfig) {
            Debug.Log("SetRecordingConfiguration: " + JsonConvert.SerializeObject(newConfig, Formatting.Indented));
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

        public void TempStartAudioRecording() {
            audioRecorder.StartRecording(motionData);
        }

        public void TempToggleAudioRecording() {
            var newConfig = RecordingConfiguration;
            newConfig.recordAudio = !RecordingConfiguration.recordAudio;
            SetRecordingConfiguration(newConfig);

            if(audioRecorder.State == RecordingState.Recording) audioRecorder.StopRecordingAndSave();
            else audioRecorder.StartRecording(motionData);
        }

        public void StartRecording() {
            startTime = Time.time;
            motionData = new MotionData();
            if(savegameManager) motionData.savegameId = savegameManager.CreateSavegame();
            
            audioRecorder?.SetIsBlocked(false);    // TODO: remove
            foreach(var recorder in activeRecorders) {
                recorder.StartRecording(motionData);
            }
            
            // TODO: from insertion
            if(GlobalStateMachine.Instance.State == GlobalState.RecordingInsertion) {
                Debug.Log("record insertion");
                originalAudioSource.mute = true;
                recordingIconSwitcher.SetIsRecording(true);
                startTimeInReplayClip = replayManager.ReplayTimeInSeconds;
                SetInteractionsAllowed(true);
            }
        }

        public void StopRecording() {
            motionData.framesPerSecond = framesPerSecond;
            motionData.clipLengthInSeconds = Time.time - startTime;

            foreach(var recorder in activeRecorders) {
                recorder.StopRecording(motionData);
            }
            audioRecorder?.SetIsBlocked(true); // TODO: remove
            
            if(RecordingConfiguration.recordAudio && audioRecorder) {
                var availableTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);
                audioRecorder.CollectAudioRecordings(motionData, availableTimestamps, startTime);
            }
            
            // TODO: from insertion
            originalAudioSource.mute = false;
            recordingIconSwitcher.SetIsRecording(false);
            SetInteractionsAllowed(false);
            if(GlobalStateMachine.Instance.State == GlobalState.RecordingInsertion) {
                Debug.Log("stop insertion");
                var originalMotionData = replayManager.GetMotionData();
                var fileName = CreateInsertionFileName();
                
                // Workaround to set the audio recording timestamp to the first keyframe's timestamp. Otherwise, it's 0.
                motionData.audioRecordings[0].timestamp = motionData.firstFrameTimestamp;
                
                originalMotionData.insertions.Add(new VRRecorder.Core.Commentary {
                    timestamp = startTimeInReplayClip,
                    durationInSeconds = motionData.clipLengthInSeconds,
                    fileName = fileName
                });
                
                FileUtils.SaveRecording(motionData, fileName);
                FileUtils.SaveRecording(originalMotionData, replayManager.GetLoadedFilePath());
                FileUtils.SaveToRecFile(originalMotionData, replayManager.GetLoadedFilePath());
                replayManager?.LoadMotionDataFromFile(replayManager.GetLoadedFilePath());

            }
            else {
                SaveRecording();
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

        private void SaveRecording() {
            var fileName = GenerateFileName();
            FileUtils.SaveRecording(motionData, fileName);
            FileUtils.SaveToRecFile(motionData, fileName);
        }
        
        private static string GenerateFileName() {
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
            var lastLoadedScene = SceneManager.GetSceneAt(SceneManager.sceneCount - 1);
            var currentSceneName = lastLoadedScene.name.Replace(' ', '_');
            var fileName = $"{currentSceneName}_{timestamp}.json";
            return fileName;
        }
        
        private string CreateInsertionFileName() {
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
            return $"insertion_{timestamp}.json";
        }
        
        private void SetInteractionsAllowed(bool value) {
            foreach(var controller in XRInteractionControllers) {
                controller.enableInputActions = value;
            }
        }
    }
}