using System;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.EventRecording {
    public class EventReplay : MonoBehaviour {
        private EventRegistry eventRegistry;


        private void Awake() {
            eventRegistry = FindObjectOfType<EventRegistry>();
        }

        public void PlayKeyframe(MotionData motionData, int currentFrameIndex) {
            foreach(var actionId in motionData.eventKeyframes[currentFrameIndex].eventIds) {
                eventRegistry.GetAction(new Guid(actionId)).Invoke();
            }
        }

        public void JumpToFrameIndex(MotionData motionData, int currentFrameIndex, int frameIndexBeforeJumping) {
            var jumpDirectionIsForward = currentFrameIndex > frameIndexBeforeJumping;
            var jumpStep = jumpDirectionIsForward ? 1 : -1;
            var startIndex = Math.Max(frameIndexBeforeJumping - 1, 0);  // -1 because frameIndex points to the next frame to replay.
            
            // apply actions/inverseActions until the target time is reached.
            for(var i = startIndex; i != currentFrameIndex; i += jumpStep) {
                foreach(var actionId in motionData.eventKeyframes[i].eventIds) {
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