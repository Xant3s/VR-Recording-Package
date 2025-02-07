using System.IO;
using UnityEngine;

namespace VRRecorder.SimpleRecording {
    public class SimpleRecorder : Recorder {
        [SerializeField] private Transform recordedObject;
        private Trajectory trajectory = new();
        private float startTime;
        
        
        public override void StartRecording() {
            startTime = Time.time;
        }

        public override void StopRecording() {
            FindObjectOfType<SimpleReplay>().Replay(trajectory.keyframes.ToArray());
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
            File.WriteAllText("Assets/Recordings/recording.json", json);
        }
    }
}