using System.Collections.Generic;
using Core;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.ObjectRecording {
    public class ObjectRecorder : Recorder {
        public readonly Dictionary<string, Transform> recordTransforms = new();
        
        public override void RecordFrame(Metadata metadata, ref VRRecorder.Core.Frame frame, float timestamp) {
            if(recordTransforms == null || recordTransforms.Count == 0) return;
            
            if (frame.objects == null) {
                frame.objects = new List<ObjectKeyframe>(recordTransforms.Count);
            }
            
            foreach(var (id, t) in recordTransforms) {
                frame.objects.Add(new ObjectKeyframe {
                    transformId = id,
                    position = t.position,
                    rotation = t.rotation
                });
            }
        }
    }
}
