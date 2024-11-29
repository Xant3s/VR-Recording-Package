using System;
using UnityEngine;
using UnityEngine.Events;

namespace VRRecorder {
    public class ReplayManager : MonoBehaviour {
        [SerializeField] private Animator animator;
        [SerializeField] private float speed = 1;
        [SerializeField][Range(0, 1)] private float normalizedStartTime;
        private bool firstStart = true;
        private float animationLength;

        public UnityEvent OnReplayStart;
        public UnityEvent OnReplayPaused;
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
                NormalizedAnimationTime = Math.Min(animState.normalizedTime, 1);
                AnimationTime = NormalizedAnimationTime * animationLength;
                if(Mathf.Approximately(NormalizedAnimationTime, 1)) {
                    animator.enabled = false;
                    OnReplayPaused?.Invoke();
                }
            }
        }

        public void TogglePlayState() {
            animator.enabled = !animator.enabled;
            if(animator.enabled) {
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