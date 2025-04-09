using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using VRRecorder.Utils;

namespace VRRecorder {
    public abstract class ReplayManager : MonoBehaviour {
        [SerializeField] protected float speed = 1;
        [SerializeField][Range(0, 1)] protected float normalizedStartTime;
        protected float clipLengthInSeconds;


        public UnityEvent OnReplayStart;
        public UnityEvent OnReplayPaused;
        public UnityEvent OnReplayFinished;
        public bool IsPlaying { get; protected set; }
        public bool IsLooping { get; protected set; }
        public float NormalizedReplayTime { get; protected set; }
        public float ReplayTimeInSeconds { get; protected set; } 
        public float NormalizedStartTime {
            get => normalizedStartTime;
            set {
                normalizedStartTime = value;
                ReplayTimeInSeconds = normalizedStartTime * clipLengthInSeconds;
            }
        }

        public virtual void TogglePlayState() {
            IsPlaying = !IsPlaying;
            if(IsPlaying) {
                OnReplayStart.Invoke();
            }
            else {
                OnReplayPaused.Invoke();
            }
        }
        
        public virtual void SetPlayState(bool isPlaying) {
            IsPlaying = isPlaying;
            if(IsPlaying) {
                OnReplayStart.Invoke();
            }
            else {
                OnReplayPaused.Invoke();
            }
        }

        public void ToggleIsLooping() {
            IsLooping = !IsLooping;
        }

        public static List<string> GetReplayClipNames() {
            var recordingsPath = FileUtils.GetRecordingsPath();
            var replayClipNames = new List<string>();
            foreach(var file in System.IO.Directory.GetFiles(recordingsPath)) {
                if(System.IO.Path.GetExtension(file) != ".json") continue;
                replayClipNames.Add(System.IO.Path.GetFileNameWithoutExtension(file));
            }
            return replayClipNames;
        }
    }
}
