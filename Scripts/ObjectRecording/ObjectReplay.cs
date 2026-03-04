using System;
using Core;
using VRRecorder.Binary;
using VRRecorder.Core;

namespace VRRecorder.ObjectRecording {
    public class ObjectReplay : Player {
        private ObjectRecorder objectRecorder;


        private void Awake() {
            objectRecorder = FindObjectOfType<ObjectRecorder>();
        }

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            if(objectRecorder?.recordTransforms == null) return;
            var frame = batch.Frames[localFrameIndex];
            ApplyObjectsFromFrame(frame);
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeJumping, Func<int, VRRecorder.Core.Frame?> getFrame) {
            if(objectRecorder?.recordTransforms == null) return;
            var frame = getFrame(targetFrameIndex);
            if (!frame.HasValue) return;
            ApplyObjectsFromFrame(frame.Value);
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
