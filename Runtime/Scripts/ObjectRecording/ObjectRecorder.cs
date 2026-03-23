using System.Collections.Generic;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.ObjectRecording {
    public class ObjectRecorder : Recorder {
        public readonly Dictionary<string, RecordedTransform> recordTransforms = new();
        private readonly Dictionary<string, (Vector3 pos, Quaternion rot)> lastStates = new();
        private const float positionThreshold = 0.001f;
        private const float rotationThreshold = 0.01f;
        

        public override void StartRecording(Metadata metadata) {
            lastStates.Clear();
        }

        public override void RecordFrame(Metadata metadata, ref Frame frame, float timestamp) {
            if(recordTransforms == null || recordTransforms.Count == 0) return;

            frame.objects ??= new List<ObjectKeyframe>(recordTransforms.Count);

            foreach(var (id, recordedTransform) in recordTransforms) {
                var isLocal = recordedTransform.IsLocalToRecordedParent;
                var position = isLocal ? recordedTransform.transform.localPosition : recordedTransform.transform.position;
                var rotation = isLocal ? recordedTransform.transform.localRotation : recordedTransform.transform.rotation;

                if(ShouldRecordTransform(id, position, rotation, frame.isKeyframe)) {
                    var keyframe = CreateKeyframe(id, position, rotation, isLocal);
                    frame.objects.Add(keyframe);
                    lastStates[id] = (position, rotation);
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