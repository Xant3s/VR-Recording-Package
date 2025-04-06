using System;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using VRRecorder.AudioRecording;
using VRRecorder.SimpleRecording;
using VRRecorder.Utils;

namespace VRRecorder {
    public class CommentaryModeManager : MonoBehaviour {
        [SerializeField] private SimpleReplay simpleReplay;
        [SerializeField] private AudioRecorder audioRecorder;
        [SerializeField] private HandRecorder handRecorder;
        [SerializeField] private AudioSource replayAudioSource;
        [SerializeField] private InputActionProperty recordButton;
        [SerializeField] private ActionBasedController[] XRInteractionControllers;
        private const int framesPerSecond = 30;
        private FixedFrameTime fixedFrameTime;
        private bool allowRecording;

        public bool IsRecording { get; private set; }


        private void Awake() {
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(handRecorder.RecordFrame);
            handRecorder.framesPerSecond = framesPerSecond;
            handRecorder.Init(audioRecorder);
        }

        private void Start() {
            simpleReplay.OnReplayStart.AddListener(EnableCommentaryMode);
            simpleReplay.OnReplayPaused.AddListener(DisableCommentaryMode);
            simpleReplay.OnReplayFinished.AddListener(() => {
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
                handRecorder.StartRecording();
                audioRecorder.StartRecording();
            }
            else {
                handRecorder.StopRecording();   // Also stops audio recording.
                replayAudioSource.mute = false;
                var originalMotionData = simpleReplay.GetMotionData();
                var commentaryMotionData = handRecorder.GetMotionData();
                var fileName = CreateFileName();
                
                var eitherTrajectory = GetEitherValidTrajectory(commentaryMotionData);
                originalMotionData.commentaries.Add(new Commentary {
                    timestamp = eitherTrajectory.keyframes[0].timestamp,
                    durationInSeconds = eitherTrajectory.keyframes.Count / ((float)framesPerSecond),
                    fileName = fileName
                });
                
                SaveRecording(commentaryMotionData, fileName);
                SaveRecording(originalMotionData, simpleReplay.GetLoadedFilePath());
                // TODO: remap start time to replay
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
        
        // Return the trajectory that has more keyframes. They should either have the same number of keyframes or one of them should have 0.
        private HandTrajectory GetEitherValidTrajectory(MotionData motionData) {
            if(motionData.leftHandTrajectory == null && motionData.rightHandTrajectory == null) return null;
            if(motionData.leftHandTrajectory?.keyframes.Count > motionData.rightHandTrajectory?.keyframes.Count) {
                return motionData.leftHandTrajectory;
            }
            return motionData.rightHandTrajectory;
        }
    }
}