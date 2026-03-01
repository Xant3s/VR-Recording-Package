using System;
using Core;
using VRRecorder.Core;

namespace VRRecorder.EventRecording {
    public class EventReplay : Player {
        private EventRegistry eventRegistry;

        private void Awake() {
            eventRegistry = FindObjectOfType<EventRegistry>();
        }

        public override void PlayNextKeyframe(MotionData motionData, int currentFrameIndex) {
            var frame = motionData.frames[currentFrameIndex];
            if(frame == null || frame.events == null || frame.events.Count == 0) return;

            foreach(var e in frame.events) {
                eventRegistry.GetAction(e.eventID).Invoke(e.parameters.ToArray());
            }
        }

        public override void JumpToKeyframeAtIndex(MotionData motionData, int currentFrameIndex, int frameIndexBeforeJumping) {
            var jumpDirectionIsForward = currentFrameIndex > frameIndexBeforeJumping;
            var jumpStep = jumpDirectionIsForward ? 1 : -1;
            var startIndex = Math.Max(frameIndexBeforeJumping - 1, 0);

            for(var i = startIndex; i != currentFrameIndex; i += jumpStep) {
                var frame = motionData.frames[i];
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
