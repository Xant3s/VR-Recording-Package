using UnityEngine;

namespace VRRecorder.SimpleRecording {
    public class SimpleReplay : ReplayManager {
        [SerializeField] private Transform replayObject;
        [SerializeField] [Range(1, 144)] private int framesPerSecond = 30;
        private Keyframe[] keyframes;
        private FixedFrameTime fixedFrameTime;
        private int currentFrameIndex;
        
        
        public void Replay(Keyframe[] frames) {
            keyframes = frames;
            clipLength = (float) keyframes.Length / framesPerSecond;
        }

        private void Awake() {
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(PlayNextFrame);
            FindObjectOfType<ReplayUI>().timeSlider.onValueChanged.AddListener(JumpInTime);
        }

        private void Update() {
            if(!IsPlaying || keyframes == null || keyframes.Length == 0) return;
            fixedFrameTime.Update();
        }

        private void PlayNextFrame() {
            if(currentFrameIndex >= keyframes.Length) {
                if(IsLooping) {
                    currentFrameIndex = 0;
                }
                else {
                    IsPlaying = false;
                    return;
                }
            }
            // replayObject.localPosition = keyframes[currentFrameIndex].position;
            // replayObject.localRotation = keyframes[currentFrameIndex].rotation;
            AnimationTime = keyframes[currentFrameIndex].timestamp;
            NormalizedAnimationTime = AnimationTime / clipLength;
            currentFrameIndex++;
        }

        private void JumpInTime(float normalizedTargetTime) {
            // A faster method would be to estimate which keyframe is closest to the target time,
            // then search in both directions (time-wise) and abort as soon as the time delta is increasing again.
            var targetTime = normalizedTargetTime * clipLength;
            var minDelta = float.MaxValue;
            for(var i = 0; i < keyframes.Length; i++) {
                var delta = Mathf.Abs(keyframes[i].timestamp - targetTime);
                if(delta < minDelta) {
                    minDelta = delta;
                    currentFrameIndex = i;
                }
                else {
                    return; // currentFrameIndex is now set to the closest keyframe.
                }
            }
        }

        public override void TogglePlayState() {
            IsPlaying = !IsPlaying;
        }
    }
}