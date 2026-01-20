using System.Collections.Generic;
using Core;
using UnityEngine;
using VRRecorder.Core;
using Keyframe = VRRecorder.Core.Keyframe;

namespace VRRecorder.ObjectRecording {
    public class ObjectRecorder : Recorder {
        public readonly Dictionary<string, Transform> recordTransforms = new();
        private Dictionary<string, Trajectory> trajectoryLookupTable;
        
        
        public override void StartRecording(MotionData motionData) {
            motionData.recordedObjectTrajectories = new List<Trajectory>(recordTransforms.Count);
            trajectoryLookupTable = new Dictionary<string, Trajectory>(recordTransforms.Count);
            
            foreach(var (id, _) in recordTransforms) {
                var trajectory = new Trajectory { transformId = id };
                motionData.recordedObjectTrajectories.Add(trajectory);
                trajectoryLookupTable[id] = trajectory;
            }
        }
        
        public override void RecordFrame(MotionData motionData, float timestamp) {
            if(recordTransforms == null || trajectoryLookupTable == null) return;
            
            foreach(var (id, t) in recordTransforms) {
                var correspondingTrajectory = trajectoryLookupTable[id];
                correspondingTrajectory.keyframes.Add(new Keyframe {
                    timestamp = timestamp,
                    position = t.position,
                    rotation = t.rotation
                });
            }
        }

        public override void StopRecording(MotionData motionData) {
            trajectoryLookupTable = null;
            DeduplicateTrajectories(motionData);
        }

        private static void DeduplicateTrajectories(MotionData motionData) {
            foreach(var trajectory in motionData.recordedObjectTrajectories) {
                var deduplicatedKeyframes = new List<Keyframe>();
                Keyframe previousKeyframe = null;
                foreach(var keyframe in trajectory.keyframes) {
                    if(previousKeyframe == null || keyframe.position != previousKeyframe.position || keyframe.rotation != previousKeyframe.rotation) {
                        deduplicatedKeyframes.Add(keyframe);
                        previousKeyframe = keyframe;
                    }
                }
                trajectory.keyframes = deduplicatedKeyframes;
            }
        }
    }
}