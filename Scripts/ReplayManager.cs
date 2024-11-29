using System;
using UnityEngine;
using UnityEngine.Events;

namespace VRRecorder {
    public class ReplayManager : MonoBehaviour {
        [SerializeField] private Animator animator;
        [SerializeField] private float speed = 1;
        [SerializeField][Range(0, 1)] private float normalizedStartTime;
        private bool firstStart = true;
        private bool stopWhenFinished = true;
        private float animationLength;

        public UnityEvent OnReplayStart;
        public UnityEvent OnReplayPaused;
        public UnityEvent OnReplayFinished;
        public bool IsPlaying => animator.enabled;
        public float NormalizedAnimationTime { get; private set; }
        public float AnimationTime { get; private set; }
        public float NormalizedStartTime {
            get => normalizedStartTime;
            set => normalizedStartTime = value;
        }


        private void Start() {
            if(!animator) return;
            animator.speed = speed;
            animator.enabled = false;
        }

        private void Update() {
            if(animator.enabled) {
                var animState = animator.GetCurrentAnimatorStateInfo(0);
                NormalizedAnimationTime = animState.normalizedTime % 1;    // animState.normalizedTime keeps increasing even past 1, i.e. when the clip is done playing.
                AnimationTime = NormalizedAnimationTime * animationLength;
                var animationIsFinished = Mathf.Abs(NormalizedAnimationTime - 1) < 0.003f;
                if(animationIsFinished && stopWhenFinished) {
                    stopWhenFinished = false;
                    animator.enabled = false;
                    normalizedStartTime = NormalizedAnimationTime;
                    OnReplayFinished?.Invoke();
                }
            }
        }
        
        private void SetStopWhenFinished() => stopWhenFinished = true;

        public void TogglePlayState() {
            animator.enabled = !animator.enabled;
            if(animator.enabled) {
                Invoke(nameof(SetStopWhenFinished), 0.01f);
                animator.Play(0, -1, normalizedStartTime);
                OnReplayStart?.Invoke();
            }
            else {
                normalizedStartTime = NormalizedAnimationTime;
                OnReplayPaused?.Invoke();
            }
            
            if(firstStart) {
                firstStart = false;
                animationLength = animator.GetCurrentAnimatorClipInfo(0)[0].clip.length;
                animator.Play(0, -1, normalizedStartTime);
            }
        }
    }
}