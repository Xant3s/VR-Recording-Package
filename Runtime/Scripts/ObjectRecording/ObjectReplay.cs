using System;
using VRRecorder.Core;
using VRRecorder.Binary;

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
            Func<int, VRRecorder.Core.Frame?> getFrame) {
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

        private void ApplyObjectsFromFrame(VRRecorder.Core.Frame frame) {
            if(frame.objects == null) return;

            foreach(var obj in frame.objects) {
                if(objectRecorder.recordTransforms.TryGetValue(obj.transformId, out var recordTransform)) {
                    recordTransform.position = obj.position;
                    recordTransform.rotation = obj.rotation;
                }
            }
        }
    }
}