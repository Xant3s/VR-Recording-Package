using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using VRRecorder.AudioRecording;
using VRRecorder.Core;
using VRRecorder.GestureRecording;
using VRRecorder.Utils;

namespace VRRecorder.Commentary {
    public class CommentaryRecorder : MonoBehaviour, CanRecord {
        [SerializeField] private GestureRecorder gestureRecorder;
        [SerializeField] private AudioRecorder audioRecorder;
        [SerializeField] private RecordingIndicatorUI recordingIndicatorUI;
        [SerializeField] private InputActionProperty recordButton;

        private ReplayManager replayManager;
        private ReplayUI replayUI;
        private RecordingIconSwitcher recordingIconSwitcher;
        private AudioSource originalAudioSource;
        
        // TODO: custom
        private Button keepExistingButton;
        private Button deleteExistingButton;
        
        
        private FixedFrameTime fixedFrameTime;
        private MotionData motionData = new();
        private const int framesPerSecond = 30;
        private float startTime;
        private float startTimeInReplayClip;

        
        public UnityEvent OnStartRecording { get; } = new();
        public UnityEvent OnStopRecording { get; } = new();
        public UnityEvent OnBlockedStartRecording { get; } = new();
        public RecordingState State { get; private set; } = RecordingState.Blocked;

        
        private void Awake() {
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(RecordFrame);
        }

        private void Start() {
            // replayManager = FindObjectOfType<ReplayManager>();
            // replayUI = FindObjectOfType<ReplayUI>();
            // recordingIconSwitcher = FindObjectOfType<RecordingIconSwitcher>();
            //
            // // TODO: custom
            // keepExistingButton = replayUI.commentaryOverlapPromptKeepExistingButton;
            // deleteExistingButton = replayUI.commentaryOverlapPromptDeleteExistingButton;
            //
            // originalAudioSource = replayManager.GetComponent<AudioSource>();
            // replayManager.OnReplayStart.AddListener(EnableCommentaryMode);
            // replayManager.OnReplayPaused.AddListener(DisableCommentaryMode);
            // replayManager.OnReplayFinished.AddListener(DisableCommentaryMode);
            // replayManager.OnDisableReplayMode.AddListener(_ => DisableCommentaryMode());
            //
            // recordButton.action.Enable();
            // recordButton.action.performed += _ => ToggleRecording();
        }

        private void Update() {
            // if(State != RecordingState.Recording) return;
            // fixedFrameTime.Update();
        }
        
        private void EnableCommentaryMode() {
            State = RecordingState.Idle;
        }

        private void DisableCommentaryMode() {
            if(State == RecordingState.Recording) {
                ToggleRecording();
            }
            
            State = RecordingState.Blocked;
        }
        
        public void ToggleRecording() {
            // if(State == RecordingState.Idle) {
            //     State = RecordingState.Recording;
            //     recordingIconSwitcher.SetIsRecording(true);
            //     StartRecording();
            // }
            // else if(State == RecordingState.Recording) {
            //     State = RecordingState.Idle;
            //     recordingIconSwitcher.SetIsRecording(false);
            //     StopRecording();
            //     originalAudioSource.mute = false;
            //     var originalMotionData = replayManager.GetMotionData();
            //     var fileName = CreateFileName();
            //     
            //     // Workaround to set the audio recording timestamp to the first keyframe's timestamp. Otherwise, it's 0.
            //     motionData.audioRecordings[0].timestamp = motionData.firstFrameTimestamp;
            //
            //     // TODO: custom
            //     var newCommentary = new Core.Commentary {
            //         timestamp = startTimeInReplayClip,
            //         durationInSeconds = motionData.clipLengthInSeconds,
            //         fileName = fileName
            //     };
            //
            //     // TODO: custom
            //     var hasOverlap = CheckForOverlap(newCommentary, originalMotionData);
            //     if(hasOverlap) {
            //         if(replayManager.IsPlaying) replayManager.TogglePlayState();
            //         replayUI.SetCommentaryOverlapDialogVisibility(true);
            //         keepExistingButton.onClick.AddListener(() => KeepExistingCommentary(motionData));
            //         deleteExistingButton.onClick.AddListener(() => DeleteExistingCommentary(newCommentary, fileName, originalMotionData));
            //     }
            //     else {
            //         Save(originalMotionData, newCommentary, fileName);
            //     }
            // }
        }

        private void Save(MotionData originalMotionData, Core.Commentary newCommentary, string fileName) {
            originalMotionData.commentaries.Add(newCommentary);
            FileUtils.SaveRecording(motionData, fileName);
            FileUtils.SaveRecording(originalMotionData, replayManager.GetLoadedFilePath());
            FileUtils.SaveToRecFile(originalMotionData, replayManager.GetLoadedFilePath());
            replayManager?.LoadMotionDataFromFile(replayManager.GetLoadedFilePath());
        }

        // TODO: custom
        private void KeepExistingCommentary(MotionData commentaryMotionData) {
            var audioPath = Path.Combine(FileUtils.GetRecordingsPath(), commentaryMotionData.audioRecordings[0].fileName);
            if(File.Exists(audioPath)) File.Delete(audioPath);
            replayUI.SetCommentaryOverlapDialogVisibility(false);
            keepExistingButton.onClick.RemoveAllListeners();
        }

        // TODO: custom
        private void DeleteExistingCommentary(Core.Commentary newCommentary, string fileName, MotionData originalMotionData) {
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

            Save(originalMotionData, newCommentary, fileName);
            replayUI.SetCommentaryOverlapDialogVisibility(false);
            deleteExistingButton.onClick.RemoveAllListeners();
        }

        private void StartRecording() {
            // startTime = Time.time;
            // motionData = new MotionData(); // Reset the motion data.
            // recordingIndicatorUI?.OnStartCommentaryRecording();
            // audioRecorder.SetIsBlocked(false);
            // originalAudioSource.mute = true;
            // startTimeInReplayClip = replayManager.ReplayTimeInSeconds;
            // audioRecorder.StartRecording(motionData);
            // OnStartRecording?.Invoke();
        }

        private void StopRecording() {
            // recordingIndicatorUI?.OnStopRecording();
            // if(audioRecorder) {
            //     if(audioRecorder.State == RecordingState.Recording) audioRecorder.StopRecordingAndSave();
            //     audioRecorder.SetIsBlocked(true);
            // }
            // motionData.framesPerSecond = framesPerSecond;
            // motionData.clipLengthInSeconds = motionData.totalFrameCount / ((float)framesPerSecond);
            // var availableTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);
            // audioRecorder.CollectAudioRecordings(motionData, availableTimestamps, startTime);
            // OnStopRecording?.Invoke();
        }

        private void RecordFrame() {
            // var timestamp = Time.time - startTime;
            // if(Mathf.Approximately(motionData.firstFrameTimestamp, -1)) motionData.firstFrameTimestamp = timestamp;
            // motionData.lastFrameTimestamp = timestamp;
            // motionData.totalFrameCount++;
            // gestureRecorder?.RecordFrame(motionData, timestamp);
        }
        
        // TODO: custom
        private bool CheckForOverlap(Core.Commentary newCommentary, MotionData originalMotionData) {
            return GetOverlappingCommentaries(newCommentary, originalMotionData).Count > 0;
        }
        
        // TODO: custom
        private List<string> GetOverlappingCommentaries(Core.Commentary newCommentary, MotionData originalMotionData) {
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

        private string CreateFileName() {
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
            return $"commentary_{timestamp}.json";
        }
    }
}