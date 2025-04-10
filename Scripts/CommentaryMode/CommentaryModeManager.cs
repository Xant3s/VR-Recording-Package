using System;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;
using UnityEngine.XR.Interaction.Toolkit;
using VRRecorder.AudioRecording;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder {
    public class CommentaryModeManager : MonoBehaviour {
        [FormerlySerializedAs("simpleReplay")] [SerializeField] private ReplayManager replayManager;
        [SerializeField] private AudioRecorder audioRecorder;
        [SerializeField] private HandRecorder handRecorder;
        [SerializeField] private AudioSource replayAudioSource;
        [SerializeField] private InputActionProperty recordButton;
        [SerializeField] private ActionBasedController[] XRInteractionControllers;
        private const int framesPerSecond = 30;
        private FixedFrameTime fixedFrameTime;
        private float startTimeInReplayClip;
        private bool allowRecording;

        public bool IsRecording { get; private set; }


        private void Awake() {
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(handRecorder.RecordFrame);
            handRecorder.framesPerSecond = framesPerSecond;
            handRecorder.Init(audioRecorder);
        }

        private void Start() {
            replayManager.OnReplayStart.AddListener(EnableCommentaryMode);
            replayManager.OnReplayPaused.AddListener(DisableCommentaryMode);
            replayManager.OnReplayFinished.AddListener(() => {
                DisableCommentaryMode();
                if(IsRecording) {
                    ToggleRecording();
                }
            });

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
        }

        private void ToggleRecording() {
            if(!allowRecording) return;
            IsRecording = !IsRecording;
            if(IsRecording) {
                replayAudioSource.mute = true;
                audioRecorder.allowAudioRecording = true;
                startTimeInReplayClip = replayManager.ReplayTimeInSeconds;
                handRecorder.StartRecording();
                audioRecorder.StartRecording();
            }
            else {
                handRecorder.StopRecording();   // Also stops audio recording.
                replayAudioSource.mute = false;
                var originalMotionData = replayManager.GetMotionData();
                var commentaryMotionData = handRecorder.GetMotionData();
                var fileName = CreateFileName();
                
                // Workaround to set the audio recording timestamp to the first keyframe's timestamp. Otherwise, it's 0.
                commentaryMotionData.audioRecordings[0].timestamp = handRecorder.GetEitherValidTrajectory().keyframes[0].timestamp;
                
                originalMotionData.commentaries.Add(new Commentary {
                    timestamp = startTimeInReplayClip,
                    durationInSeconds = commentaryMotionData.clipLengthInSeconds,
                    fileName = fileName
                });
                
                SaveRecording(commentaryMotionData, fileName);
                SaveRecording(originalMotionData, replayManager.GetLoadedFilePath());
            }
        }
        
        private void SaveRecording(MotionData motionData, string fileName) {
            var json = JsonUtility.ToJson(motionData, true);
            var folderPath = FileUtils.GetRecordingsPath();
            Directory.CreateDirectory(folderPath);  // Ensure the directory exists (CreateDirectory does nothing if it already exists)
            var filePath = Path.Combine(folderPath, fileName);
            File.WriteAllText(filePath, json);
        }

        private string CreateFileName() {
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
            return $"commentary_{timestamp}.json";
        }
    }
}