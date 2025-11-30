using System;
using Core;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.EventRecording {
    public class EventReplay : Player {
        private EventRegistry eventRegistry;


        private void Awake() {
            eventRegistry = FindObjectOfType<EventRegistry>();
        }

        public override void PlayNextKeyframe(MotionData motionData, int currentFrameIndex) {
            var timestamp = MotionDataUtils.GetTimestampForIndex(motionData, currentFrameIndex);
            var eventKeyframe = motionData.eventKeyframes.Find(x => Math.Abs(x.timestamp - timestamp) < 0.00001f);
            if(eventKeyframe == null) return;
            
            foreach(var e in eventKeyframe.events) {
                eventRegistry.GetAction(e.eventID).Invoke(e.parameters.ToArray());
            }
        }

        public override void JumpToKeyframeAtIndex(MotionData motionData, int currentFrameIndex, int frameIndexBeforeJumping) {
            var jumpDirectionIsForward = currentFrameIndex > frameIndexBeforeJumping;
            var jumpStep = jumpDirectionIsForward ? 1 : -1;
            var startIndex = Math.Max(frameIndexBeforeJumping - 1, 0);  // -1 because frameIndex points to the next frame to replay.
            var allTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);

            // apply actions/inverseActions until the target time is reached.
            for(var i = startIndex; i != currentFrameIndex; i += jumpStep) {
                var correspondingTimestamp = allTimestamps[i];
                var eventKeyframe = motionData.eventKeyframes.Find(x => Math.Abs(x.timestamp - correspondingTimestamp) < 0.00001f);
                if(eventKeyframe == null) continue;
                
                foreach(var e in eventKeyframe.events) {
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