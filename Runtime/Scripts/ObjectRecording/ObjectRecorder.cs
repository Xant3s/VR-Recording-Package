using System.Collections.Generic;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.ObjectRecording {
    public class ObjectRecorder : Recorder {
        public readonly Dictionary<string, RecordedTransform> recordTransforms = new();
        private readonly Dictionary<string, (Vector3 pos, Quaternion rot)> lastStates = new();
        private List<KeyValuePair<string, RecordedTransform>> sortedTransforms;
        private const float positionThreshold = 0.001f;
        private const float positionThresholdSq = positionThreshold * positionThreshold;
        private const float rotationThreshold = 0.01f;


        private void Start() {
            sortedTransforms = new List<KeyValuePair<string, RecordedTransform>>(recordTransforms.Count);
            SortTransformsByDepth();
        }

        public override void StartRecording(Metadata metadata) {
            lastStates.Clear();
        }

        private void SortTransformsByDepth() {
            sortedTransforms.Clear();

            foreach(var kvp in recordTransforms)
                sortedTransforms.Add(kvp);

            sortedTransforms.Sort((a, b) => a.Value.Depth.CompareTo(b.Value.Depth));
        }

        internal static int GetDepth(Transform t) {
            var depth = 0;
            while(t.parent != null) { depth++; t = t.parent; }
            return depth;
        }

        public override void RecordFrame(Metadata metadata, ref Frame frame, float timestamp) {
            if(recordTransforms == null || recordTransforms.Count == 0) return;
            if(sortedTransforms == null || sortedTransforms.Count != recordTransforms.Count)
                SortTransformsByDepth();

            frame.EnsureInitialized(objectCapacity: recordTransforms.Count);

            var needsRebuild = false;
            foreach(var (id, recordedTransform) in sortedTransforms) {
                if(!recordedTransform) {
                    needsRebuild = true;
                    continue;
                }

                var position = recordedTransform.transform.position;
                var rotation = recordedTransform.transform.rotation;

                if(ShouldRecordTransform(id, position, rotation, frame.isKeyframe)) {
                    var keyframe = CreateKeyframe(id, position, rotation);
                    frame.objects.Add(keyframe);
                    lastStates[id] = (position, rotation);
                }
            }

            if(needsRebuild) SortTransformsByDepth();
        }

        private bool ShouldRecordTransform(string id, Vector3 position, Quaternion rotation, bool isKeyframe) {
            if(isKeyframe) return true;

            var isFirstFrame = !lastStates.TryGetValue(id, out var last);
            if(isFirstFrame) return true;

            var rotDiff = Quaternion.Angle(rotation, last.rot);
            return (position - last.pos).sqrMagnitude > positionThresholdSq || rotDiff > rotationThreshold;
        }

        private static ObjectKeyframe CreateKeyframe(string id, Vector3 position, Quaternion rotation) => new() {
            transformId = id,
            position = position,
            rotation = rotation
        };
    }
}