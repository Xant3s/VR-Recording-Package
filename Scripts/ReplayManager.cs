using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace VRRecorder {
    public class ReplayManager : MonoBehaviour {
        [SerializeField] private Animator animator;
        [SerializeField] private AnimationClip placeholderClip;
        [SerializeField] private AnimationClip clip;
        [SerializeField] private float speed = 1;
        [SerializeField][Range(0, 1)] private float normalizedStartTime;
        private float animationLength;
        private bool justStarted;

        public UnityEvent OnReplayStart;
        public UnityEvent OnReplayPaused;
        public UnityEvent OnReplayFinished;
        public bool IsPlaying { get; private set; }
        public bool IsLooping { get; private set; }
        public float NormalizedAnimationTime { get; private set; }
        public float AnimationTime { get; private set; }
        public float NormalizedStartTime {
            get => normalizedStartTime;
            set {
                normalizedStartTime = value;
                AnimationTime = normalizedStartTime * animationLength;
            }
        }

        private void Start() {
            Debug.Assert(animator != null, "Animator is null");
            Debug.Assert(clip != null, "AnimationClip is null");
            animationLength = clip.length;
            var overrideController = CreateAnimatorOverrideController();
            animator.runtimeAnimatorController = overrideController;
            animator.speed = speed;
            animator.enabled = false;
        }

        private void Update() {
            var animatorState = animator.GetCurrentAnimatorStateInfo(0);
            var isPlaying = animator.enabled && animatorState.IsName("Animate");

            if (isPlaying) {
                justStarted = false;
                NormalizedAnimationTime = animatorState.normalizedTime;
                AnimationTime = NormalizedAnimationTime * animationLength;
            } else if (animator.enabled && IsLooping) {
                animator.Play("Animate");
            } else if (!justStarted && animator.enabled) {
                animator.enabled = false;
                normalizedStartTime = 0;
                AnimationTime = 0;
                NormalizedAnimationTime = 0;
                OnReplayFinished?.Invoke();
            }
        }

        public void TogglePlayState() {
            animator.enabled = !animator.enabled;
            IsPlaying = animator.enabled;
            if(animator.enabled) {
                animationLength = clip.length;
                justStarted = true;
                animator.Play("Animate", 0, normalizedStartTime);
                OnReplayStart?.Invoke();
            } else {
                normalizedStartTime = NormalizedAnimationTime;
                OnReplayPaused?.Invoke();
            }
        }

        public void ToggleIsLooping() {
            IsLooping = !IsLooping;
        }

        private AnimatorOverrideController CreateAnimatorOverrideController() {
            var baseController = Resources.Load<RuntimeAnimatorController>("ReplayAnimationController");

            if (baseController == null) {
                Debug.LogError("ReplayAnimationController not found. Please ensure it's available in Resources.");
                return null;
            }

            var overrideController = new AnimatorOverrideController(baseController);

            // The "Animate" state is using the placeholder clip which is now replaced.
            var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>> {
                new(placeholderClip, clip)
            };
            overrideController.ApplyOverrides(overrides);
            return overrideController;
        }
    }
}
