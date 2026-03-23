using System.Collections.Generic;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.ObjectRecording {
    public class ObjectRecorder : Recorder {
        public readonly Dictionary<string, Transform> recordTransforms = new();
        private readonly Dictionary<string, (Vector3 pos, Quaternion rot)> lastStates = new();
        private const float positionThreshold = 0.001f;
        private const float rotationThreshold = 0.01f;
        

        public override void StartRecording(Metadata metadata) {
            lastStates.Clear();
        }

        public override void RecordFrame(Metadata metadata, ref Frame frame, float timestamp) {
            if(recordTransforms == null || recordTransforms.Count == 0) return;

            frame.objects ??= new List<ObjectKeyframe>(recordTransforms.Count);

            foreach(var (id, t) in recordTransforms) {
                bool isLocal = false;
                if (t.parent != null && t.parent.TryGetComponent<RecordedTransform>(out _)) {
                    isLocal = true;
                }

                var pos = isLocal ? t.localPosition : t.position;
                var rot = isLocal ? t.localRotation : t.rotation;

                if(ShouldRecordTransform(id, pos, rot, frame.isKeyframe)) {
                    var keyframe = CreateKeyframe(id, pos, rot, isLocal);
                    frame.objects.Add(keyframe);
                    lastStates[id] = (pos, rot);
                }
            }
        }

        private bool ShouldRecordTransform(string id, Vector3 position, Quaternion rotation, bool isKeyframe) {
            if(isKeyframe) return true;

            var isFirstFrame = !lastStates.TryGetValue(id, out var last);
            if(isFirstFrame) return true;

            var posDiff = Vector3.Distance(position, last.pos);
            var rotDiff = Quaternion.Angle(rotation, last.rot);
            return posDiff > positionThreshold || rotDiff > rotationThreshold;
        }

        private static ObjectKeyframe CreateKeyframe(string id, Vector3 position, Quaternion rotation, bool isLocal) => new() {
            transformId = id,
            position = position,
            rotation = rotation,
            isLocal = isLocal
        };
    }
}