using System;
using System.Collections.Generic;
using Core;
using VRRecorder.Core;

namespace VRRecorder.EventRecording {
    public class EventReplay : Player {
        private EventRegistry eventRegistry;
        private IReadOnlyList<(int frameIndex, List<Event> events)> _eventIndex;


        private void Awake() {
            eventRegistry = FindObjectOfType<EventRegistry>();
        }

        public override void Init(MotionData data) {
            _eventIndex = data.frames.GetEventIndex();
        }

        public override void PlayNextKeyframe(MotionData motionData, int currentFrameIndex) {
            var frame = motionData.frames[currentFrameIndex];
            if(frame == null || frame.events == null || frame.events.Count == 0) return;

            foreach(var e in frame.events) {
                eventRegistry.GetAction(e.eventID).Invoke(e.parameters.ToArray());
            }
        }

        public override void JumpToKeyframeAtIndex(MotionData motionData, int currentFrameIndex, int frameIndexBeforeJumping) {
            if (_eventIndex != null) {
                // Window mode: use pre-built event index (frame data may not be loaded)
                JumpUsingEventIndex(currentFrameIndex, frameIndexBeforeJumping);
                return;
            }
            // List mode: original code path (unchanged)
            var jumpDirectionIsForward = currentFrameIndex > frameIndexBeforeJumping;
            var jumpStep = jumpDirectionIsForward ? 1 : -1;
            var startIndex = Math.Max(frameIndexBeforeJumping - 1, 0);

            for(var i = startIndex; i != currentFrameIndex; i += jumpStep) {
                var frame = motionData.frames[i];
                if(frame.events == null || frame.events.Count == 0) continue;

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

        private void JumpUsingEventIndex(int currentFrameIndex, int frameIndexBeforeJumping) {
            var forward = currentFrameIndex > frameIndexBeforeJumping;
            var start = Math.Max(frameIndexBeforeJumping - 1, 0);

            foreach (var (frameIdx, events) in _eventIndex) {
                bool inRange = forward
                    ? (frameIdx >= start && frameIdx < currentFrameIndex)
                    : (frameIdx <= start && frameIdx > currentFrameIndex);
                if (!inRange) continue;
                foreach (var e in events) {
                    if (forward)
                        eventRegistry.GetAction(e.eventID).Invoke(e.parameters.ToArray());
                    else
                        eventRegistry.GetInverseAction(e.eventID).Invoke(e.parameters.ToArray());
                }
            }
        }
    }
}
