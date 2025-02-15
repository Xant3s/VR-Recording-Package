using UnityEngine;
using UnityEngine.Events;

namespace VRRecorder {
    public abstract class ReplayManager : MonoBehaviour {
        [SerializeField] protected float speed = 1; // TODO: speed unused
        [SerializeField][Range(0, 1)] protected float normalizedStartTime;  // TODO: explain
        protected float clipLength; // TODO: rename


        public UnityEvent OnReplayStart;
        public UnityEvent OnReplayPaused;
        public UnityEvent OnReplayFinished;
        public bool IsPlaying { get; protected set; }
        public bool IsLooping { get; protected set; }
        public float NormalizedAnimationTime { get; protected set; }    // TODO: rename?
        public float AnimationTime { get; protected set; }  // TODO: rename
        public float NormalizedStartTime {
            get => normalizedStartTime;
            set {
                normalizedStartTime = value;
                AnimationTime = normalizedStartTime * clipLength;
            }
        }

        public void TogglePlayState() {
            IsPlaying = !IsPlaying;
        }

        public void ToggleIsLooping() {
            IsLooping = !IsLooping;
        }
    }
}
