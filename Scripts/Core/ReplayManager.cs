using System.Collections.Generic;
using System.IO;
using VRRecorder.Bookmarks;
using VRRecorder.EventRecording;
using UnityEngine;
using UnityEngine.Events;
using VRRecorder.AudioRecording;
using VRRecorder.ObjectRecording;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class ReplayManager : MonoBehaviour {
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private TextAsset initialReplayClip;
        [SerializeField] private Transform leftHandReplayTarget;
        [SerializeField] private Transform rightHandReplayTarget;
        [SerializeField] private Transform[] recordTransforms;
        [SerializeField] private float speed = 1;
        [SerializeField][Range(0, 1)] private float normalizedStartTime;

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
        
        private readonly ObjectReplay objectReplay = new();
        private EventReplay eventReplay;
        private BookmarkReplay bookmarkReplay;
        private CommentaryUI commentaryUI;
        private CommentaryReplay commentaryReplay;
        private MotionData motionData;
        private FixedFrameTime fixedFrameTime;
        private Animator leftHandReplayAnimator;
        private Animator rightHandReplayAnimator;
        private string loadedFilePath;
        private static readonly int gripParam = Animator.StringToHash("Grip");
        private static readonly int triggerParam = Animator.StringToHash("Trigger");
        private float clipLengthInSeconds;
        private int currentFrameIndex;


        private void Awake() {
            eventReplay = FindObjectOfType<EventReplay>();
            bookmarkReplay = FindObjectOfType<BookmarkReplay>();
            audioReplay = FindObjectOfType<AudioReplay>();
            commentaryUI = FindObjectOfType<CommentaryUI>();
            commentaryReplay = FindObjectOfType<CommentaryReplay>();
            leftHandReplayAnimator = leftHandReplayTarget?.GetComponent<Animator>();
            rightHandReplayAnimator = rightHandReplayTarget?.GetComponent<Animator>();
            FindObjectOfType<ReplayUI>()?.timeSlider?.onValueChanged.AddListener(JumpToTime);
        }
        
        private void Start() {
            if(initialReplayClip != null) {
                motionData = JsonUtility.FromJson<MotionData>(initialReplayClip.text);
                SetMotionData(motionData);
            }
            leftHandReplayTarget.gameObject.SetActive(false);
            rightHandReplayTarget.gameObject.SetActive(false);
            leftHandReplayAnimator = leftHandReplayTarget?.GetComponentInChildren<Animator>();
            rightHandReplayAnimator = rightHandReplayTarget?.GetComponentInChildren<Animator>();
        }
        
        private void Update() {
            if(!IsPlaying || TrajectoriesNullOrEmpty()) return;
            fixedFrameTime.Update();
        }

        public void LoadMotionDataFromFile(string filePath) {
            loadedFilePath = filePath;
            var clip = System.IO.File.ReadAllText(filePath);
            SetMotionData(JsonUtility.FromJson<MotionData>(clip));
        }

        public void SetMotionData(MotionData motionData) {
            this.motionData = motionData;
            clipLengthInSeconds = motionData.clipLengthInSeconds;
            var eitherTrajectory = GetEitherValidTrajectory();
            currentFrameIndex = Mathf.FloorToInt(eitherTrajectory.keyframes.Count * NormalizedStartTime);
            objectReplay.SetRecordedTransforms(recordTransforms);
            fixedFrameTime = new FixedFrameTime(motionData.framesPerSecond);
            fixedFrameTime.SetCallback(PlayNextFrame);
            fixedFrameTime.speed = speed;
            if(bookmarkReplay != null) {
                bookmarkReplay.ClearBookmarks();
                bookmarkReplay.CreateBookmarks(motionData);
            }
            if(commentaryUI != null) {
                commentaryUI.ClearAnnotations();
                commentaryUI.CreateAnnotations(motionData);
            }
        }
        
        public void TogglePlayState() {
            var eitherTrajectory = GetEitherValidTrajectory();
            var clipFinished = currentFrameIndex >= eitherTrajectory.keyframes.Count;
            if(clipFinished) JumpToTime(0);
            IsPlaying = !IsPlaying;
            if(IsPlaying) {
                OnReplayStart.Invoke();
            }
            else {
                OnReplayPaused.Invoke();
            }
            leftHandReplayTarget.gameObject.SetActive(IsPlaying);
            rightHandReplayTarget.gameObject.SetActive(IsPlaying);
            if(audioReplay != null) {
                if(IsPlaying) {
                    audioReplay.Resume();
                }
                else {
                    audioReplay.Pause();
                }
            }
            if(commentaryReplay != null) {
                commentaryReplay.TogglePlayState();
            }
        }
        
        public bool HasInitialReplayClip() => initialReplayClip != null;
        
        public MotionData GetMotionData() => motionData;
        
        public string GetLoadedFilePath() => loadedFilePath;
        
        public void ToggleIsLooping() => IsLooping = !IsLooping;
        
        public static List<string> GetReplayClipNames() {
            var recordingsPath = FileUtils.GetRecordingsPath();
            var replayClipNames = new List<string>();
            foreach(var file in Directory.GetFiles(recordingsPath)) {
                if(Path.GetExtension(file) != ".json") continue;
                replayClipNames.Add(Path.GetFileNameWithoutExtension(file));
            }
            return replayClipNames;
        }

        private void PlayNextFrame() {
            var eitherTrajectory = GetEitherValidTrajectory();
            
            if(currentFrameIndex >= eitherTrajectory.keyframes.Count) {
                if(IsLooping) {
                    JumpToTime(0);
                }
                else {
                    IsPlaying = false;
                    OnReplayFinished?.Invoke();
                    return;
                }
            }

            if(leftHandReplayTarget) {
                leftHandReplayTarget.position = motionData.leftHandTrajectory.keyframes[currentFrameIndex].position;
                leftHandReplayTarget.rotation = motionData.leftHandTrajectory.keyframes[currentFrameIndex].rotation;
                leftHandReplayAnimator.SetFloat(triggerParam, motionData.leftHandTrajectory.keyframes[currentFrameIndex].animationName == "pinch" ? 1 : 0);
                leftHandReplayAnimator.SetFloat(gripParam, motionData.leftHandTrajectory.keyframes[currentFrameIndex].animationName == "fist" ? 1 : 0);
            }

            if(rightHandReplayTarget) {
                rightHandReplayTarget.position = motionData.rightHandTrajectory.keyframes[currentFrameIndex].position;
                rightHandReplayTarget.rotation = motionData.rightHandTrajectory.keyframes[currentFrameIndex].rotation;
                rightHandReplayAnimator.SetFloat(triggerParam, motionData.rightHandTrajectory.keyframes[currentFrameIndex].animationName == "pinch" ? 1 : 0);
                rightHandReplayAnimator.SetFloat(gripParam, motionData.rightHandTrajectory.keyframes[currentFrameIndex].animationName == "fist" ? 1 : 0);
            }

            objectReplay.PlayKeyframe(motionData, currentFrameIndex);

            if(eventReplay) {
                eventReplay.PlayKeyframe(motionData, currentFrameIndex);
            }

            if(audioReplay) {
                audioReplay.TryStartPlayingAudio(motionData, GetEitherValidTrajectory().keyframes[currentFrameIndex].timestamp);
            }

            if(commentaryReplay) {
                commentaryReplay.TryStartPlayingCommentary(motionData, GetEitherValidTrajectory().keyframes[currentFrameIndex].timestamp);
            }

            ReplayTimeInSeconds = eitherTrajectory.keyframes[currentFrameIndex].timestamp;
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;
            currentFrameIndex++;
        }

        public void JumpToTime(float normalizedTargetTime) {
            var frameIndexBeforeJumping = currentFrameIndex;
            
            // Get target frame index:
            // A faster method would be to estimate which keyframe is closest to the target time,
            // then search in both directions (time-wise) and abort as soon as the time delta is increasing again.
            var eitherTrajectory = GetEitherValidTrajectory();
            var targetTime = normalizedTargetTime * clipLengthInSeconds;
            var minDelta = float.MaxValue;
            for(var i = 0; i < eitherTrajectory.keyframes.Count; i++) {
                var delta = Mathf.Abs(eitherTrajectory.keyframes[i].timestamp - targetTime);
                if(delta < minDelta) {
                    minDelta = delta;
                    currentFrameIndex = i;
                }
                else {
                    break; // currentFrameIndex is now set to the closest keyframe.
                }
            }
            
            if(currentFrameIndex == frameIndexBeforeJumping) {
                // nothing to do.
                return;
            }
            
            objectReplay.PlayKeyframe(motionData, currentFrameIndex);
            eventReplay.JumpToFrameIndex(motionData, currentFrameIndex, frameIndexBeforeJumping);   // TODO: play target keyframe?
            if(audioReplay) audioReplay.JumpToTime(targetTime, motionData, IsPlaying);
            
            if(commentaryReplay) {
                var playingCommentary = false;
                foreach(var commentary in motionData.commentaries) {
                    var startTime = commentary.timestamp;
                    var endTime = commentary.timestamp + commentary.durationInSeconds;
                    if(targetTime >= startTime && targetTime <= endTime) {
                        playingCommentary = true;
                        var filePath = Path.Combine(FileUtils.GetRecordingsPath(), commentary.fileName);
                        commentaryReplay.LoadMotionDataFromFile(filePath);
                        var commentaryNormalizedTargetTime = (targetTime - startTime) / commentary.durationInSeconds;
                        commentaryReplay.JumpToTime(commentaryNormalizedTargetTime);
                        commentaryReplay.SetPlayState(IsPlaying);
                        break;
                    }
                }

                if(!playingCommentary) {
                    commentaryReplay.Unload();
                }
            }
            
            PlayNextFrame();    // Play one frame to ensure hands are in the correct position.
        }

        private bool TrajectoriesNullOrEmpty() {
            return (motionData.leftHandTrajectory == null && motionData.rightHandTrajectory == null) ||
                   (motionData.leftHandTrajectory?.keyframes.Count == 0 && motionData.rightHandTrajectory?.keyframes.Count == 0);
        }

        // Return the trajectory that has more keyframes. They should either have the same number of keyframes or one of them should have 0.
        private HandTrajectory GetEitherValidTrajectory() {
            if(motionData.leftHandTrajectory == null && motionData.rightHandTrajectory == null) return null;
            if(motionData.leftHandTrajectory?.keyframes.Count > motionData.rightHandTrajectory?.keyframes.Count) {
                return motionData.leftHandTrajectory;
            }
            return motionData.rightHandTrajectory;
        }
    }
}