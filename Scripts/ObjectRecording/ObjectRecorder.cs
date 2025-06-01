using System.Collections.Generic;
using UnityEngine;
using VRRecorder.Core;
using Keyframe = VRRecorder.Core.Keyframe;

namespace VRRecorder.ObjectRecording {
    public class ObjectRecorder : MonoBehaviour {
        [SerializeField] private Transform[] recordTransforms;


        private void Start() {
            var replayManager = FindObjectOfType<ReplayManager>();
            replayManager.recordTransforms = recordTransforms;
        }

        public void StartRecording(MotionData motionData) {
            motionData.recordedObjectTrajectories = new List<Trajectory>(recordTransforms.Length);
            for(var i = 0; i < recordTransforms.Length; i++) {
                motionData.recordedObjectTrajectories.Add(new Trajectory());
            }
        }
        
        public void RecordFrame(MotionData motionData, float timestamp) {
            if(recordTransforms == null) return;
            for(var i = 0; i < recordTransforms.Length; i++) {
                var recordTransform = recordTransforms[i];
                motionData.recordedObjectTrajectories[i].keyframes.Add(new Keyframe {
                    timestamp = timestamp,
                    position = recordTransform.position,
                    rotation = recordTransform.rotation
                });
            }
        }
    }
}