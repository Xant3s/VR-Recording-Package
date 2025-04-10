using System;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.GestureRecording {
    public class GestureReplay : MonoBehaviour {
        [SerializeField] private Transform leftHandReplayTarget;
        [SerializeField] private Transform rightHandReplayTarget;

        private static readonly int gripParam = Animator.StringToHash("Grip");
        private static readonly int triggerParam = Animator.StringToHash("Trigger");
        private Animator leftHandReplayAnimator;
        private Animator rightHandReplayAnimator;

        
        private void Awake() {
            leftHandReplayAnimator = leftHandReplayTarget?.GetComponent<Animator>();
            rightHandReplayAnimator = rightHandReplayTarget?.GetComponent<Animator>();
        }

        private void Start() {
            leftHandReplayTarget.gameObject.SetActive(false);
            rightHandReplayTarget.gameObject.SetActive(false);
            leftHandReplayAnimator = leftHandReplayTarget?.GetComponentInChildren<Animator>();
            rightHandReplayAnimator = rightHandReplayTarget?.GetComponentInChildren<Animator>();
        }

        public void SetPlayState(bool isPlaying) {
            leftHandReplayTarget.gameObject.SetActive(isPlaying);
            rightHandReplayTarget.gameObject.SetActive(isPlaying);
        }

        public void PlayKeyframe(MotionData motionData, int frameIndex) {
            if(leftHandReplayTarget) {
                leftHandReplayTarget.position = motionData.leftHandTrajectory.keyframes[frameIndex].position;
                leftHandReplayTarget.rotation = motionData.leftHandTrajectory.keyframes[frameIndex].rotation;
                leftHandReplayAnimator.SetFloat(triggerParam, motionData.leftHandTrajectory.keyframes[frameIndex].animationName == "pinch" ? 1 : 0);
                leftHandReplayAnimator.SetFloat(gripParam, motionData.leftHandTrajectory.keyframes[frameIndex].animationName == "fist" ? 1 : 0);
            }

            if(rightHandReplayTarget) {
                rightHandReplayTarget.position = motionData.rightHandTrajectory.keyframes[frameIndex].position;
                rightHandReplayTarget.rotation = motionData.rightHandTrajectory.keyframes[frameIndex].rotation;
                rightHandReplayAnimator.SetFloat(triggerParam, motionData.rightHandTrajectory.keyframes[frameIndex].animationName == "pinch" ? 1 : 0);
                rightHandReplayAnimator.SetFloat(gripParam, motionData.rightHandTrajectory.keyframes[frameIndex].animationName == "fist" ? 1 : 0);
            }
        }
    }
}