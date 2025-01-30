using System.Collections.Generic;
using UnityEngine;

namespace VRRecorder.SimpleRecording {
    public class SimpleRecorder : Recorder {
        [SerializeField] private Transform recordedObject;
        
        private List<Keyframe> keyframes = new();
        private float startTime;
        
        
        public override void StartRecording() {
            startTime = Time.time;
        }

        public override void StopRecording() {
            FindObjectOfType<SimpleReplay>().Replay(keyframes.ToArray());
        }

        public override void RecordFrame() {
            keyframes.Add(new Keyframe {
                timestamp = Time.time - startTime,
                position = recordedObject.localPosition,
                rotation = recordedObject.localRotation
            });
        }
    }
}