using System;
using Core;
using VRRecorder.Binary;
using VRRecorder.Core;

namespace VRRecorder.EventRecording {
    public class EventReplay : Player {
        private EventRegistry eventRegistry;

        private void Awake() {
            eventRegistry = FindObjectOfType<EventRegistry>();
        }

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            var frame = batch.Frames[localFrameIndex];
            if(frame == null || frame.events == null || frame.events.Count == 0) return;

            foreach(var e in frame.events) {
                eventRegistry.GetAction(e.eventID).Invoke(e.parameters.ToArray());
            }
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeJumping, Func<int, VRRecorder.Core.Frame> getFrame) {
            var jumpDirectionIsForward = targetFrameIndex > frameIndexBeforeJumping;
            var jumpStep = jumpDirectionIsForward ? 1 : -1;
            var startIndex = Math.Max(frameIndexBeforeJumping - 1, 0);

            for(var i = startIndex; i != targetFrameIndex; i += jumpStep) {
                var frame = getFrame(i);
                if(frame == null || frame.events == null || frame.events.Count == 0) continue;

                foreach(var e in frame.events) {
                    if(jumpDirectionIsForward) {
                        eventRegistry.GetAction(e.eventID).Invoke(e.parameters.ToArray());
                    }
                    else {
                        eventRegistry.GetInverseAction(e.eventID).Invoke(e.parameters.ToArray());
                    }
                }
            }
        }
    }
}
