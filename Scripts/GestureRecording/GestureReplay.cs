using Core;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.GestureRecording {
    public class GestureReplay : Player {
        [SerializeField] private Transform leftHandReplayTarget;
        [SerializeField] private Transform rightHandReplayTarget;
        [SerializeField] private Vector3 leftRotationOffset;
        [SerializeField] private Vector3 rightRotationOffset;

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

        public override void StartReplay(MotionData motionData) {
            SetReplayHandsVisible(true);
        }
        
        public override void StopReplay() {
            SetReplayHandsVisible(false);
        }

        public override void Pause() {
            SetReplayHandsVisible(false);
        }

        public void SetReplayHandsVisible(bool isPlaying) {
            leftHandReplayTarget.gameObject.SetActive(isPlaying);
            rightHandReplayTarget.gameObject.SetActive(isPlaying);
        }

        public override void PlayNextKeyframe(MotionData motionData, int frameIndex) {
            if(leftHandReplayTarget) {
                leftHandReplayTarget.position = motionData.leftHandTrajectory[frameIndex].position;
                leftHandReplayTarget.rotation = motionData.leftHandTrajectory[frameIndex].rotation;
                leftHandReplayTarget.rotation *= Quaternion.Euler(leftRotationOffset);
                leftHandReplayAnimator.SetFloat(triggerParam, motionData.leftHandTrajectory[frameIndex].animationName == "pinch" ? 1 : 0);
                leftHandReplayAnimator.SetFloat(gripParam, motionData.leftHandTrajectory[frameIndex].animationName == "fist" ? 1 : 0);
            }

            if(rightHandReplayTarget) {
                rightHandReplayTarget.position = motionData.rightHandTrajectory[frameIndex].position;
                rightHandReplayTarget.rotation = motionData.rightHandTrajectory[frameIndex].rotation;
                rightHandReplayTarget.rotation *= Quaternion.Euler(rightRotationOffset);
                rightHandReplayAnimator.SetFloat(triggerParam, motionData.rightHandTrajectory[frameIndex].animationName == "pinch" ? 1 : 0);
                rightHandReplayAnimator.SetFloat(gripParam, motionData.rightHandTrajectory[frameIndex].animationName == "fist" ? 1 : 0);
            }
        }

        public override void JumpToKeyframeAtIndex(MotionData motionData, int targetFrameIndex, int frameIndexBeforeJumping) {
            PlayNextKeyframe(motionData, targetFrameIndex);
        }
    }
}