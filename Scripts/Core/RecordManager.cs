using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using VRRecorder.GestureRecording;
using VRRecorder.Bookmarks;
using VRRecorder.EventRecording;
using VRRecorder.ObjectRecording;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;
using UnityEngine.UI;
using VRRecorder.AudioRecording;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class RecordManager: MonoBehaviour {
        [SerializeField] private SavegameManagerAdapter savegameManager;
        [SerializeField] private GestureRecorder gestureRecorder;
        [SerializeField] private ObjectRecorder objectRecorder;
        [SerializeField] private AudioRecorder audioRecorder;
        [SerializeField] private GameObject recordingIndicator;
        [SerializeField] private GameObject audioRecordingRadialProgressBar;
        [SerializeField] private Image touchIndicatorImage;
        [SerializeField] private Sprite touchEnabledSprite;
        [SerializeField] private InputActionProperty recordButton;
        [SerializeField] private InputActionProperty toggleAudioRecordingButton;
        
        [Range(1, 144)] public int framesPerSecond = 30;
        
        public bool IsRecording { get; private set; }

        private ReplayManager replayManager;
        private ReplayUI replayUI;
        private FixedFrameTime fixedFrameTime;
        private EventRecorder eventRecorder;
        private BookmarkRecorder bookmarkRecorder;
        private MotionData motionData = new();
        private float startTime;
        private bool allowRecording = true;
        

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
            recordButton.action.performed += _ => ToggleRecording();
            toggleAudioRecordingButton.action.Enable();
            toggleAudioRecordingButton.action.performed += _ => {
                if(!IsRecording && !replayManager.ReplayModeEnabled) {
                    ToggleRecording();
                    audioRecorder.StartRecording();
                    return;
                }

                if(audioRecorder.IsRecording) audioRecorder.StopRecordingAndSave();
                else if(audioRecorder.allowAudioRecording) audioRecorder.StartRecording();
            };
            replayManager.OnEnableReplayMode.AddListener(() => {
                allowRecording = false;
                audioRecordingRadialProgressBar.SetActive(false);
                if(IsRecording) StopRecording();
            });
            replayManager.OnDisableReplayMode.AddListener(() => {
                allowRecording = true;
                audioRecordingRadialProgressBar.SetActive(true);
            });
        }
        
        private void Update() {
            if(!IsRecording) return;
            fixedFrameTime.Update();
        }
        
        private void ToggleRecording() {
            if(!allowRecording) return;
            IsRecording = !IsRecording;
            if(IsRecording) StartRecording();
            else StopRecording();
        }

        public void StartRecording() {
            if(recordingIndicator) recordingIndicator.SetActive(true);
            touchIndicatorImage.sprite = touchEnabledSprite;
            startTime = Time.time;
            motionData = new MotionData();
            if(objectRecorder) objectRecorder.StartRecording(motionData);
            if(audioRecorder) audioRecorder.allowAudioRecording = true;
            if(savegameManager) motionData.savegameId = savegameManager.CreateSavegame();
        }

        public void StopRecording() {
            recordingIndicator?.SetActive(false);
            if(audioRecorder) {
                if(audioRecorder.IsRecording) audioRecorder.StopRecordingAndSave();
                audioRecorder.allowAudioRecording = false;
            }
            
            motionData.framesPerSecond = framesPerSecond;
            motionData.clipLengthInSeconds = Time.time - startTime;
            if(audioRecorder) {
                var eitherTrajectory = MotionDataUtils.GetEitherValidTrajectory(motionData);
                var availableTimestamps = eitherTrajectory.Select(keyframe => keyframe.timestamp).ToList();
                audioRecorder.CollectAudioRecordings(motionData, availableTimestamps, startTime);
            }
            
            SaveRecording();
            
            replayUI?.PopulateReplayClipDropdown();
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