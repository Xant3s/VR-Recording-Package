using System.Collections;
using UnityEngine;
using UnityEngine.Events;

namespace VRRecorder {
    public class ReplayManager : MonoBehaviour {
        [SerializeField] private Animator animator;
        [SerializeField][Range(0, 1)] private float normalizedStartTime;
        private float speed = 1;
        private float animationLength;
        private bool isLooping;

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
            }
        }

        private IEnumerator StopAnimationWhenFinished() {
            yield return new WaitForSeconds(animationLength - AnimationTime);
            animator.enabled = false;
            normalizedStartTime = 0;
            AnimationTime = 0;
            NormalizedAnimationTime = 0;
            OnReplayFinished?.Invoke();
        }

        public void TogglePlayState() {
            animator.enabled = !animator.enabled;
            if(animator.enabled) {
                animationLength = animator.GetCurrentAnimatorClipInfo(0)[0].clip.length *  1 / speed;
                animator.Play(0, -1, normalizedStartTime);
                if(!isLooping) StartCoroutine(StopAnimationWhenFinished());
                OnReplayStart?.Invoke();
            }
            else {
                normalizedStartTime = NormalizedAnimationTime;
                StopAllCoroutines();
                OnReplayPaused?.Invoke();
            }
        }
        
        public void ToggleIsLooping() {
            isLooping = !isLooping;
            if(isLooping) {
                StopAllCoroutines();
            }
            else {
                StartCoroutine(StopAnimationWhenFinished());
            }
        }

        public void SetSpeed(float newSpeed) {
            speed = newSpeed;
            animator.speed = speed;
            animationLength = animator.GetCurrentAnimatorClipInfo(0)[0].clip.length *  1 / speed;
            Debug.Log(animationLength);
            StopAllCoroutines();
            if(!isLooping) {
                StartCoroutine(StopAnimationWhenFinished());
            }
        }
    }
}