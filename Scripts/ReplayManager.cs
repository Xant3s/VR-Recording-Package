using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Events;

namespace VRRecorder {
    public class ReplayManager : MonoBehaviour {
        [SerializeField] private Animator animator;
        public AnimatorController controller;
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
            Debug.Assert(animator != null, "animator != null");
            Debug.Assert(controller != null, "controller != null");
            Debug.Assert(clip != null, "clip != null");
            var state = FindState("Animate");
            Debug.Assert(state != null, "state != null");
            state.motion = clip;
            animator.runtimeAnimatorController = controller;
            animator.speed = speed;
            animator.enabled = false;
        }

        private void Update() {
            var animatorState = animator.GetCurrentAnimatorStateInfo(0);
            var isPlaying = animator.enabled && animatorState.IsName("Animate");
            if(isPlaying) {
                justStarted = false;
                NormalizedAnimationTime = animatorState.normalizedTime;
                AnimationTime = NormalizedAnimationTime * animationLength;
            } else if(animator.enabled && IsLooping) {
                animator.Play("Animate");
            }
            else if (!justStarted && animator.enabled) {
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
            }
            else {
                normalizedStartTime = NormalizedAnimationTime;
                OnReplayPaused?.Invoke();
            }
        }
        
        public void ToggleIsLooping() {
            IsLooping = !IsLooping;
        }
        
        private AnimatorState FindState(string stateName) {
            foreach(var state in controller.layers[0].stateMachine.states) {
                if(state.state.name == stateName) {
                    return state.state;
                }
            }

            return null;
        }
    }
}