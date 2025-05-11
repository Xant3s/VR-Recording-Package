using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using VRRecorder.AudioRecording;
using VRRecorder.Core;
using VRRecorder.GestureRecording;
using VRRecorder.Utils;

namespace VRRecorder.Commentary {
    public class CommentaryRecorder : MonoBehaviour {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private GestureRecorder gestureRecorder;
        [SerializeField] private AudioRecorder audioRecorder;
        [SerializeField] private AudioSource originalAudioSource;
        [SerializeField] private GameObject recordingIndicator;
        [SerializeField] private InputActionProperty recordButton;
        [SerializeField] private ActionBasedController[] XRInteractionControllers;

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
            replayManager.OnReplayStart.AddListener(EnableCommentaryMode);
            replayManager.OnReplayPaused.AddListener(DisableCommentaryMode);
            replayManager.OnReplayFinished.AddListener(DisableCommentaryMode);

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
        
        private void ToggleRecording() {
            if(!allowRecording) return;
            IsRecording = !IsRecording;
            if(IsRecording) {
                StartRecording();
            }
            else {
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
                
                originalMotionData.commentaries.Add(newCommentary);
                RecordManager.SaveRecording(motionData, fileName);
                RecordManager.SaveRecording(originalMotionData, replayManager.GetLoadedFilePath());
                replayManager?.LoadMotionDataFromFile(replayManager.GetLoadedFilePath());
            }
        }

        private void StartRecording() {
            startTime = Time.time;
            motionData = new MotionData(); // Reset the motion data.
            recordingIndicator?.SetActive(true);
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
            var newCommentaryStart = newCommentary.timestamp;
            var newCommentaryEnd = newCommentaryStart + newCommentary.durationInSeconds;
            
            foreach(var commentary in originalMotionData.commentaries) {
                var existingCommentaryStart = commentary.timestamp;
                var existingCommentaryEnd = existingCommentaryStart + commentary.durationInSeconds;

                if(newCommentaryStart > existingCommentaryEnd || newCommentaryEnd < existingCommentaryStart)
                    continue; // No overlap

                return true;
            }

            return false;
        }

        private string CreateFileName() {
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
            return $"commentary_{timestamp}.json";
        }
    }
}