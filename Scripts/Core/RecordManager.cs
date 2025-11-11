using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Core;
using Newtonsoft.Json;
using VRRecorder.GestureRecording;
using VRRecorder.Bookmarks;
using VRRecorder.EventRecording;
using VRRecorder.ObjectRecording;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRRecorder.AudioRecording;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class RecordManager: MonoBehaviour {
        [SerializeField] private SavegameManagerAdapter savegameManager;
        [SerializeField] private GestureRecorder gestureRecorder;
        [SerializeField] private ObjectRecorder objectRecorder;
        [SerializeField] private AudioRecorder audioRecorder;
        
        // TODO: from insertion/commentary recording
        private float startTimeInReplayClip;
        private ReplayManager replayManager;
        private ReplayUI replayUI;
        private Button keepExistingButton;
        private Button deleteExistingButton;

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
            
            // TODO: from insertion/commentary recording
            replayManager = FindObjectOfType<ReplayManager>();
            replayUI = FindObjectOfType<ReplayUI>();
            keepExistingButton = replayUI.commentaryOverlapPromptKeepExistingButton;
            deleteExistingButton = replayUI.commentaryOverlapPromptDeleteExistingButton;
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

            if(RecordingConfiguration.recordAudio)
                audioRecorder.StartRecording(motionData);
            else
                audioRecorder.StopRecordingAndSave();
        }

        public void StartRecording() {
            startTime = Time.time;
            motionData = new MotionData();
            if(savegameManager) motionData.savegameId = savegameManager.CreateSavegame();
            
            foreach(var recorder in activeRecorders) {
                recorder.StartRecording(motionData);
            }
            
            // TODO: from insertion/commentary recording
            if(GlobalStateMachine.Instance.State is GlobalState.RecordingInsertion or GlobalState.PresentingReplayUI) {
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
            
            if(RecordingConfiguration.recordAudio && audioRecorder) {
                var availableTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);
                audioRecorder.CollectAudioRecordings(motionData, availableTimestamps, startTime);
            }
            
            SaveRecording();
        }

        private void SaveRecording() {
            var fileName = GenerateFileName();
            
            switch(GlobalStateMachine.Instance.State) {
                case GlobalState.Recording: {
                    Debug.Log("save as a new recording");
                    FileUtils.SaveRecording(motionData, fileName);
                    FileUtils.SaveToRecFile(motionData, fileName);
                    break;
                }
                case GlobalState.RecordingInsertion: {
                    Debug.Log("Save as insertion");
                    var originalMotionData = replayManager.GetMotionData();
                
                    // Workaround to set the audio recording timestamp to the first keyframe's timestamp. Otherwise, it's 0.
                    motionData.audioRecordings[0].timestamp = motionData.firstFrameTimestamp;
                    
                    originalMotionData.insertions.Add(new Commentary {
                        timestamp = startTimeInReplayClip,
                        durationInSeconds = motionData.clipLengthInSeconds,
                        fileName = fileName
                    });
                    
                    FileUtils.SaveRecording(motionData, fileName);
                    FileUtils.SaveRecording(originalMotionData, replayManager.GetLoadedFilePath());
                    FileUtils.SaveToRecFile(originalMotionData, replayManager.GetLoadedFilePath());
                    replayManager?.LoadMotionDataFromFile(replayManager.GetLoadedFilePath());
                    break;
                }
                case GlobalState.RecordingCommentary: {
                    Debug.Log("save as commentary");
                    var originalMotionData = replayManager.GetMotionData();
                
                    // Workaround to set the audio recording timestamp to the first keyframe's timestamp. Otherwise, it's 0.
                    motionData.audioRecordings[0].timestamp = motionData.firstFrameTimestamp;
                    
                    
                    var newCommentary = new Commentary {
                        timestamp = startTimeInReplayClip,
                        durationInSeconds = motionData.clipLengthInSeconds,
                        fileName = fileName
                    };
                    
                    var hasOverlap = CheckForOverlap(newCommentary, originalMotionData);
                    if(hasOverlap) {
                        if(replayManager.IsPlaying) replayManager.TogglePlayState();
                        replayUI.SetCommentaryOverlapDialogVisibility(true);
                        keepExistingButton.onClick.AddListener(() => KeepExistingCommentary(motionData));
                        deleteExistingButton.onClick.AddListener(() => DeleteExistingCommentary(newCommentary, fileName, originalMotionData));
                    }
                    else {
                        SaveCommentary(originalMotionData, newCommentary, fileName);
                    }
                    break;
                }
                default: 
                    throw new Exception("Cannot save a recording in the current state: " + GlobalStateMachine.Instance.State);
            }
        }
        
        private void KeepExistingCommentary(MotionData commentaryMotionData) {
            var audioPath = Path.Combine(FileUtils.GetRecordingsPath(), commentaryMotionData.audioRecordings[0].fileName);
            if(File.Exists(audioPath)) File.Delete(audioPath);
            replayUI.SetCommentaryOverlapDialogVisibility(false);
            keepExistingButton.onClick.RemoveAllListeners();
        }

        private void DeleteExistingCommentary(Commentary newCommentary, string fileName, MotionData originalMotionData) {
            var overlappingCommentaries = GetOverlappingCommentaries(newCommentary, originalMotionData);
            foreach(var commentary in overlappingCommentaries) {
                var commentaryPath = Path.Combine(FileUtils.GetRecordingsPath(), commentary);
                var commentaryMotionData = JsonUtility.FromJson<MotionData>(File.ReadAllText(commentaryPath));
                var commentaryData = originalMotionData.commentaries.First(c => c.fileName == commentary);
                var audioFileName = commentaryMotionData.audioRecordings[0].fileName;
                var audioPath = Path.Combine(FileUtils.GetRecordingsPath(), audioFileName);
                originalMotionData.commentaries.Remove(commentaryData);
                if(File.Exists(audioPath)) File.Delete(audioPath);
                if(File.Exists(commentaryPath)) File.Delete(commentaryPath);
            }

            SaveCommentary(originalMotionData, newCommentary, fileName);
            replayUI.SetCommentaryOverlapDialogVisibility(false);
            deleteExistingButton.onClick.RemoveAllListeners();
        }
        
        private bool CheckForOverlap(Commentary newCommentary, MotionData originalMotionData) {
            return GetOverlappingCommentaries(newCommentary, originalMotionData).Count > 0;
        }
        
        private List<string> GetOverlappingCommentaries(Commentary newCommentary, MotionData originalMotionData) {
            var overlappingCommentaries = new List<string>();
            var newCommentaryStart = newCommentary.timestamp;
            var newCommentaryEnd = newCommentaryStart + newCommentary.durationInSeconds;
            
            foreach(var commentary in originalMotionData.commentaries) {
                var existingCommentaryStart = commentary.timestamp;
                var existingCommentaryEnd = existingCommentaryStart + commentary.durationInSeconds;

                if(newCommentaryStart > existingCommentaryEnd || newCommentaryEnd < existingCommentaryStart)
                    continue; // No overlap

                overlappingCommentaries.Add(commentary.fileName);
            }
            return overlappingCommentaries;
        }
        
        private void SaveCommentary(MotionData originalMotionData, Commentary newCommentary, string fileName) {
            originalMotionData.commentaries.Add(newCommentary);
            FileUtils.SaveRecording(motionData, fileName);
            FileUtils.SaveRecording(originalMotionData, replayManager.GetLoadedFilePath());
            FileUtils.SaveToRecFile(originalMotionData, replayManager.GetLoadedFilePath());
            replayManager?.LoadMotionDataFromFile(replayManager.GetLoadedFilePath());
        }

        private static string GenerateFileName() {
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");

            switch(GlobalStateMachine.Instance.State) {
                case GlobalState.Recording: {
                    var lastLoadedScene = SceneManager.GetSceneAt(SceneManager.sceneCount - 1);
                    var currentSceneName = lastLoadedScene.name.Replace(' ', '_');
                    var fileName = $"{currentSceneName}_{timestamp}.json";
                    return fileName;
                }
                case GlobalState.RecordingInsertion:
                    return $"insertion_{timestamp}.json";
                case GlobalState.RecordingCommentary:
                    return $"commentary_{timestamp}.json";
                default:
                    throw new Exception("Cannot generate a filename for the current state: " + GlobalStateMachine.Instance.State);
            }
        }
    }
}