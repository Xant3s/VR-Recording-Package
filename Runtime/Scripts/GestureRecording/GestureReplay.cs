using System;
using VRRecorder.Core;
using UnityEngine;
using VRRecorder.Binary;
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
        private SkinnedMeshRenderer[] leftHandRenderers;
        private SkinnedMeshRenderer[] rightHandRenderers;


        private void Awake() {
            leftHandReplayAnimator = leftHandReplayTarget?.GetComponentInChildren<Animator>();
            rightHandReplayAnimator = rightHandReplayTarget?.GetComponentInChildren<Animator>();
            leftHandRenderers = leftHandReplayTarget?.GetComponentsInChildren<SkinnedMeshRenderer>(true) ?? Array.Empty<SkinnedMeshRenderer>();
            rightHandRenderers = rightHandReplayTarget?.GetComponentsInChildren<SkinnedMeshRenderer>(true) ?? Array.Empty<SkinnedMeshRenderer>();
        }

        private void Start() {
            SetReplayHandsVisible(false);
        }

        public override void StartReplay(Metadata metadata) {
            SetReplayHandsVisible(true);
        }

        public override void StopReplay() {
            SetReplayHandsVisible(false);
        }

        public void SetReplayHandsVisible(bool visible) {
            foreach(var r in leftHandRenderers) r.enabled = visible;
            foreach(var r in rightHandRenderers) r.enabled = visible;
            if(leftHandReplayAnimator) leftHandReplayAnimator.enabled = visible;
            if(rightHandReplayAnimator) rightHandReplayAnimator.enabled = visible;
        }

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            if(batch == null) return;
            var frame = batch.frames[localFrameIndex];
            ApplyHandData(frame);
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeSeek,
            Func<int, Core.Frame?> getFrame) {
            // Find the nearest keyframe at or before targetFrameIndex
            var startIdx = targetFrameIndex;
            while(startIdx > 0) {
                var f = getFrame(startIdx);
                if(f.HasValue && f.Value.isKeyframe) break;
                startIdx--;
            }

            // Apply all frames from the keyframe to the target index
            for(var i = startIdx; i <= targetFrameIndex; i++) {
                var f = getFrame(i);
                if(f.HasValue) ApplyHandData(f.Value);
            }
        }

        private void ApplyHandData(Core.Frame frame) {
            if(leftHandReplayTarget && frame.leftHand != null) {
                leftHandReplayTarget.position = frame.leftHand.Value.position;
                leftHandReplayTarget.rotation = frame.leftHand.Value.rotation;
                leftHandReplayTarget.rotation *= Quaternion.Euler(leftRotationOffset);
                leftHandReplayAnimator.SetFloat(triggerParam, frame.leftHand.Value.animation == AnimationType.Pinch ? 1 : 0);
                leftHandReplayAnimator.SetFloat(gripParam, frame.leftHand.Value.animation == AnimationType.Fist  ? 1 : 0);
            }

            if(rightHandReplayTarget && frame.rightHand != null) {
                rightHandReplayTarget.position = frame.rightHand.Value.position;
                rightHandReplayTarget.rotation = frame.rightHand.Value.rotation;
                rightHandReplayTarget.rotation *= Quaternion.Euler(rightRotationOffset);
                rightHandReplayAnimator.SetFloat(triggerParam, frame.rightHand.Value.animation == AnimationType.Pinch ? 1 : 0);
                rightHandReplayAnimator.SetFloat(gripParam, frame.rightHand.Value.animation == AnimationType.Fist  ? 1 : 0);
            }
        }
    }
}