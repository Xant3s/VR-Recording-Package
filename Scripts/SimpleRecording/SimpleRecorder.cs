using System;
using System.IO;
using UnityEngine;

namespace VRRecorder.SimpleRecording {
    public class SimpleRecorder : Recorder {
        [SerializeField] private Transform recordedObject;  // TODO: allow multiple.
        private Trajectory trajectory = new();  // TODO: hardcorded. Should be one trajectory per recorded object.
        private float startTime;
        
        
        public override void StartRecording() {
            startTime = Time.time;
        }

        public override void StopRecording() {
            FindObjectOfType<SimpleReplay>()?.SetTrajectory(trajectory);
            SaveRecording();
        }

        public override void RecordFrame() {
            trajectory.keyframes.Add(new Keyframe {
                timestamp = Time.time - startTime,
                position = recordedObject.localPosition,
                rotation = recordedObject.localRotation
            });
        }

        public void SaveRecording() {
            var json = JsonUtility.ToJson(trajectory, true);
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
            var fileName = $"recording_{timestamp}.json";
            var filePath = Path.Combine("Assets/Recordings", fileName);
            File.WriteAllText(filePath, json);        }
    }
}