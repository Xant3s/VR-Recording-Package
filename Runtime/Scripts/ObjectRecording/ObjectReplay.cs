using System;
using UnityEngine;
using VRRecorder.Core;
using VRRecorder.Binary;
using Metadata = VRRecorder.Core.Metadata;

namespace VRRecorder.ObjectRecording {
    public class ObjectReplay : Player {
        private ObjectRecorder objectRecorder;

        private void Awake() {
            objectRecorder = FindObjectOfType<ObjectRecorder>();
        }

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            if(batch == null || objectRecorder?.recordTransforms == null) return;
            var frame = batch.frames[localFrameIndex];
            ApplyObjectsFromFrame(frame);
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeSeek,
            Func<int, Core.Frame?> getFrame) {
            if(objectRecorder?.recordTransforms == null) return;

            // Find the nearest keyframe at or before targetFrameIndex
            var startIdx = targetFrameIndex;
            while(startIdx > 0) {
                var f = getFrame(startIdx);
                if(f.HasValue && f.Value.isKeyframe) break;
                startIdx--;
            }

            // Apply all frames from the keyframe to the target index
            for(var i = startIdx; i <= targetFrameIndex; i++) {
                var f = getFrame(i);
                if(f.HasValue) ApplyObjectsFromFrame(f.Value);
            }
        }

        private void ApplyObjectsFromFrame(Core.Frame frame) {
            if(frame.objects == null || objectRecorder?.recordTransforms == null) return;

            frame.objects.Sort((a, b) => {
                var hasA = objectRecorder.recordTransforms.TryGetValue(a.transformId, out var ra);
                var hasB = objectRecorder.recordTransforms.TryGetValue(b.transformId, out var rb);
                if(!hasA || ra == null) return hasB && rb != null ? 1 : 0;
                if(!hasB || rb == null) return -1;
                return ObjectRecorder.GetDepth(ra.transform).CompareTo(ObjectRecorder.GetDepth(rb.transform));
            });

            foreach(var obj in frame.objects) {
                if(objectRecorder.recordTransforms.TryGetValue(obj.transformId, out var recorded) && recorded != null) {
                    recorded.transform.position = obj.position;
                    recorded.transform.rotation = obj.rotation;
                }
            }
        }
    }
}