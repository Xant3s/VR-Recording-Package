using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using VRRecorder.AudioRecording;
using VRRecorder.Core;
using VRRecorder.GestureRecording;
using VRRecorder.Utils;

namespace VRRecorder.Commentary {
    public class CommentaryRecorder : MonoBehaviour {
        [SerializeField] private GestureRecorder gestureRecorder;
        [SerializeField] private AudioRecorder audioRecorder;
        [SerializeField] private GameObject recordingIndicator;
        [SerializeField] private Image touchIndicatorImage;
        [SerializeField] private Sprite touchDisabledSprite;
        [SerializeField] private InputActionProperty recordButton;
        [SerializeField] private ActionBasedController[] XRInteractionControllers;

        private ReplayManager replayManager;
        private ReplayUI replayUI;
        private AudioSource originalAudioSource;
        private Button keepExistingButton;
        private Button deleteExistingButton;
        private FixedFrameTime fixedFrameTime;
        private MotionData motionData = new();
        private const int framesPerSecond = 30;
        private float startTime;
        private float startTimeInReplayClip;
        private bool allowRecording;

        public bool IsRecording { get; private set; }
        
        
        private void Awake() {
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(RecordFrame);
        }

        private void Start() {
            replayManager = FindObjectOfType<ReplayManager>();
            replayUI = FindObjectOfType<ReplayUI>();
            keepExistingButton = replayUI.commentaryOverlapPromptKeepExistingButton;
            deleteExistingButton = replayUI.commentaryOverlapPromptDeleteExistingButton;
            originalAudioSource = replayManager.GetComponent<AudioSource>();
            replayManager.OnReplayStart.AddListener(EnableCommentaryMode);
            replayManager.OnReplayPaused.AddListener(DisableCommentaryMode);
            replayManager.OnReplayFinished.AddListener(DisableCommentaryMode);
            replayManager.OnDisableReplayMode.AddListener(DisableCommentaryMode);

            recordButton.action.Enable();
            recordButton.action.performed += _ => ToggleRecording();
        }

        private void Update() {
            if(!IsRecording) return;
            fixedFrameTime.Update();
        }
        
        private void EnableCommentaryMode() {
            allowRecording = true;
            foreach(var controller in XRInteractionControllers) {
                controller.enableInputActions = false;
            }
        }

        private void DisableCommentaryMode() {
            allowRecording = false;
            foreach(var controller in XRInteractionControllers) {
                controller.enableInputActions = true;
            }
            if(IsRecording) {
                ToggleRecording();
            }
        }
        
        public void ToggleRecording() {
            if(!IsRecording && allowRecording) {
                IsRecording = !IsRecording;
                StartRecording();
            }
            else if(IsRecording) {
                IsRecording = !IsRecording;
                StopRecording();
                originalAudioSource.mute = false;
                var originalMotionData = replayManager.GetMotionData();
                var fileName = CreateFileName();
                
                // Workaround to set the audio recording timestamp to the first keyframe's timestamp. Otherwise, it's 0.
                motionData.audioRecordings[0].timestamp = MotionDataUtils.GetEitherValidTrajectory(motionData)[0].timestamp;

                var newCommentary = new Core.Commentary {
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
                    Save(originalMotionData, newCommentary, fileName);
                }
            }
        }

        private void Save(MotionData originalMotionData, Core.Commentary newCommentary, string fileName) {
            originalMotionData.commentaries.Add(newCommentary);
            RecordManager.SaveRecording(motionData, fileName);
            RecordManager.SaveRecording(originalMotionData, replayManager.GetLoadedFilePath());
            FileUtils.SaveToRecFile(originalMotionData, replayManager.GetLoadedFilePath());
            replayManager?.LoadMotionDataFromFile(replayManager.GetLoadedFilePath());
        }

        private void KeepExistingCommentary(MotionData commentaryMotionData) {
            var audioPath = Path.Combine(FileUtils.GetRecordingsPath(), commentaryMotionData.audioRecordings[0].fileName);
            if(File.Exists(audioPath)) File.Delete(audioPath);
            replayUI.SetCommentaryOverlapDialogVisibility(false);
            keepExistingButton.onClick.RemoveAllListeners();
        }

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
            startTime = Time.time;
            motionData = new MotionData(); // Reset the motion data.
            recordingIndicator?.SetActive(true);
            touchIndicatorImage.sprite = touchDisabledSprite;
            audioRecorder.allowAudioRecording = true;
            originalAudioSource.mute = true;
            startTimeInReplayClip = replayManager.ReplayTimeInSeconds;
            audioRecorder.StartRecording();
        }

        private void StopRecording() {
            if(recordingIndicator) recordingIndicator.SetActive(false);
            if(audioRecorder) {
                if(audioRecorder.IsRecording) audioRecorder.StopRecordingAndSave();
                audioRecorder.allowAudioRecording = false;
            }
            motionData.framesPerSecond = framesPerSecond;
            var eitherTrajectory = MotionDataUtils.GetEitherValidTrajectory(motionData);
            motionData.clipLengthInSeconds = eitherTrajectory.Count / ((float)framesPerSecond);
            var availableTimestamps = eitherTrajectory.Select(keyframe => keyframe.timestamp).ToList();
            audioRecorder.CollectAudioRecordings(motionData, availableTimestamps, startTime);
        }

        private void RecordFrame() {
            var timestamp = Time.time - startTime;
            gestureRecorder?.RecordFrame(motionData, timestamp);
        }

        private bool CheckForOverlap(Core.Commentary newCommentary, MotionData originalMotionData) {
            return GetOverlappingCommentaries(newCommentary, originalMotionData).Count > 0;
        }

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