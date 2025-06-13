using System.Collections.Generic;
using UnityEngine;
using VRRecorder.Core;
using Keyframe = VRRecorder.Core.Keyframe;

namespace VRRecorder.ObjectRecording {
    public class ObjectRecorder : MonoBehaviour {
        public readonly Dictionary<string, Transform> recordTransforms = new();

        
        public void StartRecording(MotionData motionData) {
            motionData.recordedObjectTrajectories = new List<Trajectory>(recordTransforms.Count);
            for(var i = 0; i < recordTransforms.Count; i++) {
                motionData.recordedObjectTrajectories.Add(new Trajectory());
            }
        }
        
        public void RecordFrame(MotionData motionData, float timestamp) {
            if(recordTransforms == null) return;
            foreach(var (id, t) in recordTransforms) {
                var correspondingTrajectory = motionData.recordedObjectTrajectories.Find(trajectory => trajectory.transformId == id);
                if(correspondingTrajectory == null) {
                    correspondingTrajectory = new Trajectory { transformId = id };
                    motionData.recordedObjectTrajectories.Add(correspondingTrajectory);
                }
                correspondingTrajectory.keyframes.Add(new Keyframe {
                    timestamp = timestamp,
                    position = t.position,
                    rotation = t.rotation
                });
            }
        }
    }
}