using System;
using UnityEngine;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.EventRecording {
    public class EventReplay : MonoBehaviour {
        private EventRegistry eventRegistry;


        private void Awake() {
            eventRegistry = FindObjectOfType<EventRegistry>();
        }

        public void PlayKeyframe(MotionData motionData, float currentTimestamp) {
            var eventKeyframe = motionData.eventKeyframes.Find(x => Math.Abs(x.timestamp - currentTimestamp) < 0.00001f);
            if(eventKeyframe == null) return;
            
            foreach(var actionId in eventKeyframe.eventIds) {
                eventRegistry.GetAction(new Guid(actionId)).Invoke();
            }
        }

        public void JumpToFrameIndex(MotionData motionData, int currentFrameIndex, int frameIndexBeforeJumping) {
            var jumpDirectionIsForward = currentFrameIndex > frameIndexBeforeJumping;
            var jumpStep = jumpDirectionIsForward ? 1 : -1;
            var startIndex = Math.Max(frameIndexBeforeJumping - 1, 0);  // -1 because frameIndex points to the next frame to replay.
            var eitherTrajectory = MotionDataUtils.GetEitherValidTrajectory(motionData);

            // apply actions/inverseActions until the target time is reached.
            for(var i = startIndex; i != currentFrameIndex; i += jumpStep) {
                var correspondingTimestamp = eitherTrajectory[i].timestamp;
                var eventKeyframe = motionData.eventKeyframes.Find(x => Math.Abs(x.timestamp - correspondingTimestamp) < 0.00001f);
                if(eventKeyframe == null) continue;
                
                foreach(var actionId in eventKeyframe.eventIds) {
                    if(jumpDirectionIsForward) {
                        eventRegistry.GetAction(new Guid(actionId)).Invoke();
                    }
                    else {
                        eventRegistry.GetInverseAction(new Guid(actionId)).Invoke();
                    }
                }
            }
            
            PlayKeyframe(motionData, currentFrameIndex);
        }
    }
}