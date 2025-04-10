using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using VRRecorder.AudioRecording;
using VRRecorder.Core;

namespace VRRecorder {
    public class HandRecorder: MonoBehaviour {
        [SerializeField] private GameObject recordingIndicator;
        [SerializeField] private Transform leftHand;
        [SerializeField] private Transform rightHand;
        [SerializeField] private InputActionProperty leftPinchAction;
        [SerializeField] private InputActionProperty rightPinchAction;
        [SerializeField] private InputActionProperty leftFistAction;
        [SerializeField] private InputActionProperty rightFistAction;
        
        [HideInInspector] public int framesPerSecond;
        
        private AudioRecorder audioRecorder;
        private MotionData motionData = new();
        private float startTime;

        
        private void Start() {
            leftPinchAction.action.Enable();
            rightPinchAction.action.Enable();
            leftFistAction.action.Enable();
            rightFistAction.action.Enable();
        }

        public void Init(AudioRecorder pAudioRecorder) {
            audioRecorder = pAudioRecorder;
        }

        public void StartRecording() {
            if(recordingIndicator) recordingIndicator.SetActive(true);
            startTime = Time.time;
            motionData = new MotionData(); // Reset the motion data.
            audioRecorder.allowAudioRecording = true;
        }

        public void StopRecording() {
            if(recordingIndicator) recordingIndicator.SetActive(false);
            if(audioRecorder) {
                if(audioRecorder.IsRecording) audioRecorder.StopRecordingAndSave();
                audioRecorder.allowAudioRecording = false;
            }
            motionData.framesPerSecond = framesPerSecond;
            var eitherTrajectory = GetEitherValidTrajectory();
            motionData.clipLengthInSeconds = eitherTrajectory.keyframes.Count / ((float)framesPerSecond);
            AddAudioRecordings();
        }

        public void RecordFrame() {
            if(leftHand) {
                motionData.leftHandTrajectory.keyframes.Add(new HandKeyframe {
                    timestamp = Time.time - startTime,
                    position = leftHand.position,
                    rotation = leftHand.rotation,
                    animationName = GetHandState(leftPinchAction, leftFistAction)
                });
            }     
            if(rightHand) {
                motionData.rightHandTrajectory.keyframes.Add(new HandKeyframe {
                    timestamp = Time.time - startTime,
                    position = rightHand.position,
                    rotation = rightHand.rotation,
                    animationName = GetHandState(rightPinchAction, rightFistAction)
                });
            }
        }

        public MotionData GetMotionData() {
            return motionData;
        }

        private void AddAudioRecordings() { 
            var audioRecordings = audioRecorder.GetAudioRecordings();
            foreach(var audioRecording in audioRecordings) {
                var newAudioRecording = new Core.AudioRecording {
                    timestamp = GetClosestTimestamp(audioRecording.timestamp - startTime),
                    durationInSeconds = audioRecording.durationInSeconds,
                    fileName = audioRecording.fileName
                };
                motionData.audioRecordings.Add(newAudioRecording);
            }
            audioRecorder.ClearAudioRecordings();
        }
        
        private float GetClosestTimestamp(float targetTimestamp) {
            var closestTimestamp = 0f;
            var timestamps = GetEitherValidTrajectory().keyframes.Select(keyframe => keyframe.timestamp);
            foreach(var timestamp in timestamps) {
                if(Mathf.Abs(timestamp - targetTimestamp) < Mathf.Abs(closestTimestamp - targetTimestamp)) {
                    closestTimestamp = timestamp;
                }
            }
            return closestTimestamp;
        }

        private string GetHandState(InputActionProperty pinchAction, InputActionProperty fistAction) {
            if(pinchAction.action.IsPressed())
                return "pinch";
            if(fistAction.action.IsPressed())
                return "fist";
            return "open";
        }

        // Return the trajectory that has more keyframes. They should either have the same number of keyframes or one of them should have 0.
        public HandTrajectory GetEitherValidTrajectory() {
            if(motionData.leftHandTrajectory == null && motionData.rightHandTrajectory == null) return null;
            if(motionData.leftHandTrajectory?.keyframes.Count > motionData.rightHandTrajectory?.keyframes.Count) {
                return motionData.leftHandTrajectory;
            }
            return motionData.rightHandTrajectory;
        }
    }
}