using System;
using System.IO;
using UnityEngine;

namespace VRRecorder.SimpleRecording {
    public class SimpleRecorder : Recorder {
        [SerializeField] private Transform leftHand;
        [SerializeField] private Transform rightHand;
        private MotionData motionData = new();
        private float startTime;
        
        
        public override void StartRecording() {
            startTime = Time.time;
        }

        public override void StopRecording() {
            motionData.framesPerSecond = framesPerSecond;
            var eitherTrajectory = GetEitherValidTrajectory();
            motionData.clipLengthInSeconds = eitherTrajectory.keyframes.Count / ((float)framesPerSecond);
            FindObjectOfType<SimpleReplay>()?.SetMotionData(motionData);
            
            // TODO: temp for testing until UI is VR ready
            FindObjectOfType<SimpleReplay>()?.TogglePlayState();
            FindObjectOfType<ReplayUI>().TogglePlayState();
            
            SaveRecording();
        }

        public override void RecordFrame() {
            if(leftHand) {
                motionData.leftHandTrajectory.keyframes.Add(new Keyframe {
                    timestamp = Time.time - startTime,
                    position = leftHand.localPosition,
                    rotation = leftHand.localRotation
                });
            }     
            if(rightHand) {
                motionData.rightHandTrajectory.keyframes.Add(new Keyframe {
                    timestamp = Time.time - startTime,
                    position = rightHand.localPosition,
                    rotation = rightHand.localRotation
                });
            }
        }

        public void SaveRecording() {
            var json = JsonUtility.ToJson(motionData, true);
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
            var fileName = $"recording_{timestamp}.json";
            var filePath = Path.Combine("Assets/Recordings", fileName);
            File.WriteAllText(filePath, json);
        }
        
        // Return the trajectory that has more keyframes. They should either have the same number of keyframes or one of them should have 0.
        private Trajectory GetEitherValidTrajectory() {
            if(motionData.leftHandTrajectory == null && motionData.rightHandTrajectory == null) return null;
            if(motionData.leftHandTrajectory?.keyframes.Count > motionData.rightHandTrajectory?.keyframes.Count) {
                return motionData.leftHandTrajectory;
            }
            return motionData.rightHandTrajectory;
        }
    }
}