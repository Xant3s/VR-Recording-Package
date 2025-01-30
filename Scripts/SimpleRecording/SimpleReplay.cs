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
            clipLength = keyframes[keyframes.Length - 1].timestamp;
        }

        private void Awake() {
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(PlayNextFrame);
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
            replayObject.localPosition = keyframes[currentFrameIndex].position;
            replayObject.localRotation = keyframes[currentFrameIndex].rotation;
            AnimationTime = keyframes[currentFrameIndex].timestamp;
            NormalizedAnimationTime = AnimationTime / clipLength;
            currentFrameIndex++;
        }

        public override void TogglePlayState() {
            IsPlaying = !IsPlaying;
        }
    }
}