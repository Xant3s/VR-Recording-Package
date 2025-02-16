using System;
using System.IO;
using UnityEngine;

namespace VRRecorder.SimpleRecording {
    public class SimpleRecorder : Recorder {
        [SerializeField] private Transform leftHand;
        [SerializeField] private Transform rightHand;
        private Trajectory leftHandTrajectory = new();
        private Trajectory rightHandTrajectory = new();
        private float startTime;
        
        
        public override void StartRecording() {
            startTime = Time.time;
        }

        public override void StopRecording() {
            FindObjectOfType<SimpleReplay>()?.SetTrajectories(leftHandTrajectory, null);
            SaveRecording();
        }

        public override void RecordFrame() {
            if(leftHand) {
                leftHandTrajectory.keyframes.Add(new Keyframe {
                    timestamp = Time.time - startTime,
                    position = leftHand.localPosition,
                    rotation = leftHand.localRotation
                });
            }     
            if(rightHand) {
                rightHandTrajectory.keyframes.Add(new Keyframe {
                    timestamp = Time.time - startTime,
                    position = rightHand.localPosition,
                    rotation = rightHand.localRotation
                });
            }
        }

        public void SaveRecording() {
            var json = JsonUtility.ToJson(leftHandTrajectory, true);
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
            var fileName = $"recording_{timestamp}.json";
            var filePath = Path.Combine("Assets/Recordings", fileName);
            File.WriteAllText(filePath, json);
        }
    }
}