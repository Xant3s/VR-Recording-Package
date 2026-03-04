using System;
using Core;
using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.Core;
using Metadata = VRRecorder.Core.Metadata;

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

        public override void StartReplay(Metadata metadata) {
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

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            var frame = batch.Frames[localFrameIndex];

            if(leftHandReplayTarget && frame.leftHand != null) {
                leftHandReplayTarget.position = frame.leftHand.Value.position;
                leftHandReplayTarget.rotation = frame.leftHand.Value.rotation;
                leftHandReplayTarget.rotation *= Quaternion.Euler(leftRotationOffset);
                leftHandReplayAnimator.SetFloat(triggerParam, frame.leftHand.Value.animationName == "pinch" ? 1 : 0);
                leftHandReplayAnimator.SetFloat(gripParam, frame.leftHand.Value.animationName == "fist" ? 1 : 0);
            }

            if(rightHandReplayTarget && frame.rightHand != null) {
                rightHandReplayTarget.position = frame.rightHand.Value.position;
                rightHandReplayTarget.rotation = frame.rightHand.Value.rotation;
                rightHandReplayTarget.rotation *= Quaternion.Euler(rightRotationOffset);
                rightHandReplayAnimator.SetFloat(triggerParam, frame.rightHand.Value.animationName == "pinch" ? 1 : 0);
                rightHandReplayAnimator.SetFloat(gripParam, frame.rightHand.Value.animationName == "fist" ? 1 : 0);
            }
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeJumping, Func<int, VRRecorder.Core.Frame?> getFrame) {
            var maybeFrame = getFrame(targetFrameIndex);
            if (!maybeFrame.HasValue) return;
            var frame = maybeFrame.Value;

            if(leftHandReplayTarget && frame.leftHand != null) {
                leftHandReplayTarget.position = frame.leftHand.Value.position;
                leftHandReplayTarget.rotation = frame.leftHand.Value.rotation;
                leftHandReplayTarget.rotation *= Quaternion.Euler(leftRotationOffset);
                leftHandReplayAnimator.SetFloat(triggerParam, frame.leftHand.Value.animationName == "pinch" ? 1 : 0);
                leftHandReplayAnimator.SetFloat(gripParam, frame.leftHand.Value.animationName == "fist" ? 1 : 0);
            }

            if(rightHandReplayTarget && frame.rightHand != null) {
                rightHandReplayTarget.position = frame.rightHand.Value.position;
                rightHandReplayTarget.rotation = frame.rightHand.Value.rotation;
                rightHandReplayTarget.rotation *= Quaternion.Euler(rightRotationOffset);
                rightHandReplayAnimator.SetFloat(triggerParam, frame.rightHand.Value.animationName == "pinch" ? 1 : 0);
                rightHandReplayAnimator.SetFloat(gripParam, frame.rightHand.Value.animationName == "fist" ? 1 : 0);
            }
        }
    }
}