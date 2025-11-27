using System;
using System.IO;
using Core;
using UnityEngine;
using VRRecorder.Core;
using VRRecorder.Utils;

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
            SetPlayState(true);
        }
        
        public override void StopReplay() {
            SetPlayState(false);
        }

        public override void Pause() {
            SetPlayState(false);
        }

        public void SetPlayState(bool isPlaying) {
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


    public class AnnotationGestureReplay : GestureReplay {
        private MotionData annotationMotionData;
        private Core.Commentary loadedCommentary;

        
        public override void PlayNextKeyframeAtTimestamp(MotionData motionData, float currentTimestamp) {
            var commentaryToPlay = motionData.commentaries.Find(commentary => Math.Abs(commentary.timestamp - currentTimestamp) < 0.0001f);
            if(commentaryToPlay == null) return;
            if(loadedCommentary != commentaryToPlay) {
                loadedCommentary = commentaryToPlay;
                var filePath = Path.Combine(FileUtils.GetRecordingsPath(), commentaryToPlay.fileName);
                annotationMotionData = FileUtils.LoadMotionDataFromFile(filePath);
                SetPlayState(true);
            }
            // TODO: handle stop playing
            
            base.PlayNextKeyframeAtTimestamp(annotationMotionData, currentTimestamp);
        }
    }
}