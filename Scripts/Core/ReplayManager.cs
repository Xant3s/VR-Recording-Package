using UnityEngine;
using UnityEngine.Events;

namespace VRRecorder {
    public abstract class ReplayManager : MonoBehaviour {
        [SerializeField] protected float speed = 1;
        [SerializeField][Range(0, 1)] protected float normalizedStartTime;
        protected float clipLength;


        public UnityEvent OnReplayStart;
        public UnityEvent OnReplayPaused;
        public UnityEvent OnReplayFinished;
        public bool IsPlaying { get; protected set; }
        public bool IsLooping { get; protected set; }
        public float NormalizedAnimationTime { get; protected set; }
        public float AnimationTime { get; protected set; }
        public float NormalizedStartTime {
            get => normalizedStartTime;
            set {
                normalizedStartTime = value;
                AnimationTime = normalizedStartTime * clipLength;
            }
        }

        public abstract void TogglePlayState();

        public void ToggleIsLooping() {
            IsLooping = !IsLooping;
        }
    }
}
