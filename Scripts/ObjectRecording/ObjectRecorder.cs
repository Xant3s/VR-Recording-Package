using System.Collections.Generic;
using Core;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.ObjectRecording {
    public class ObjectRecorder : Recorder {
        public readonly Dictionary<string, Transform> recordTransforms = new();
        private readonly Dictionary<string, (Vector3 pos, Quaternion rot)> lastStates = new();
        private const float positionThreshold = 0.001f; // 1mm
        private const float rotationThreshold = 0.01f; // ~0.5 degrees

        public override void RecordFrame(Metadata metadata, ref Frame frame, float timestamp) {
            if(recordTransforms == null || recordTransforms.Count == 0) return;

            if(frame.objects == null) {
                frame.objects = new List<ObjectKeyframe>(recordTransforms.Count);
            }

            foreach(var (id, t) in recordTransforms) {
                var pos = t.position;
                var rot = t.rotation;

                var shouldRecord = frame.isKeyframe;
                if(!shouldRecord) {
                    if(!lastStates.TryGetValue(id, out var last)) {
                        shouldRecord = true;
                    }
                    else {
                        var posDiff = Vector3.Distance(pos, last.pos);
                        var rotDiff = Quaternion.Angle(rot, last.rot);
                        if(posDiff > positionThreshold || rotDiff > rotationThreshold) {
                            shouldRecord = true;
                        }
                    }
                }

                if(shouldRecord) {
                    frame.objects.Add(new ObjectKeyframe {
                        transformId = id,
                        position = pos,
                        rotation = rot
                    });
                    lastStates[id] = (pos, rot);
                }
            }
        }
    }
}