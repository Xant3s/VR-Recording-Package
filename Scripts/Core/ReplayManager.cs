using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VRRecorder.Bookmarks;
using VRRecorder.EventRecording;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;
using VRRecorder.AudioRecording;
using VRRecorder.Commentary;
using VRRecorder.GestureRecording;
using VRRecorder.Intersection;
using VRRecorder.ObjectRecording;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class ReplayManager : MonoBehaviour {
        [SerializeField] private GestureReplay gestureReplay;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private TextAsset initialReplayClip;
        [SerializeField] private Transform[] recordTransforms;
        [SerializeField] private float speed = 1;
        [SerializeField][Range(0, 1)] private float normalizedStartTime;

        [HideInInspector] public UnityEvent OnReplayStart;
        [HideInInspector] public UnityEvent OnReplayPaused;
        [HideInInspector] public UnityEvent OnReplayFinished;
        [HideInInspector] public UnityEvent OnSelectionChanged;
        
        public bool IsPlaying { get; protected set; }
        public bool IsLooping { get; protected set; }

        public bool IntersectionIsActive { get; set; }

        public float NormalizedReplayTime { get; protected set; }
        public float ReplayTimeInSeconds { get; protected set; } 
        public float NormalizedStartTime {
            get => normalizedStartTime;
            set {
                normalizedStartTime = value;
                ReplayTimeInSeconds = normalizedStartTime * clipLengthInSeconds;
            }
        }
        public GameObject Selection {
            get => selection;
            set {
                selection = value;
                OnSelectionChanged?.Invoke();
            }
        }

        private readonly ObjectReplay objectReplay = new();
        private EventReplay eventReplay;
        private BookmarkReplay bookmarkReplay;
        private CommentaryUI commentaryUI;
        private CommentaryReplay commentaryReplay;
        private IntersectionReplay intersectionReplay;
        private IntersectionUI intersectionUI;
        private MotionData motionData;
        private FixedFrameTime fixedFrameTime;
        private GameObject selection;
        private string loadedFilePath;
        private float clipLengthInSeconds;
        private int currentFrameIndex;


        private void Awake() {
            eventReplay = FindObjectOfType<EventReplay>();
            bookmarkReplay = FindObjectOfType<BookmarkReplay>();
            commentaryUI = FindObjectOfType<CommentaryUI>();
            commentaryReplay = FindObjectOfType<CommentaryReplay>();
            intersectionReplay = FindObjectOfType<IntersectionReplay>();
            intersectionUI = FindObjectOfType<IntersectionUI>();
            var timeSlider = FindObjectOfType<ReplayUI>()?.timeSlider;
            timeSlider?.onValueChanged.AddListener(JumpToTime);
            timeSlider?.GetComponent<PointerUpHandler>()?.onPointerUp.AddListener(SetOriginalAsActiveTrack);
        }
        
        private void Start() {
            if(initialReplayClip != null) {
                motionData = JsonUtility.FromJson<MotionData>(initialReplayClip.text);
                SetMotionData(motionData);
            }
        }
        
        private void Update() {
            if(!IsPlaying) return;
            fixedFrameTime.Update();
        }

        public void LoadMotionDataFromFile(string filePath) {
            loadedFilePath = filePath;
            var clip = File.ReadAllText(filePath);
            SetMotionData(JsonUtility.FromJson<MotionData>(clip));
        }

        public void SetMotionData(MotionData motionData) {
            this.motionData = motionData;
            clipLengthInSeconds = motionData.clipLengthInSeconds;
            var eitherTrajectory = MotionDataUtils.GetEitherValidTrajectory(motionData);
            currentFrameIndex = Mathf.FloorToInt(eitherTrajectory.Count * NormalizedStartTime);
            objectReplay.SetRecordedTransforms(recordTransforms);
            intersectionReplay?.SetRecordedTransforms(recordTransforms);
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
            if(intersectionUI != null) {
                intersectionUI.ClearAnnotations();
                intersectionUI.CreateAnnotations(motionData);
            }
        }
        
        public void TogglePlayState() {
            if(IntersectionIsActive) return;
            var eitherTrajectory = MotionDataUtils.GetEitherValidTrajectory(motionData);
            var clipFinished = currentFrameIndex >= eitherTrajectory.Count;
            if(clipFinished) JumpToTime(0);
            IsPlaying = !IsPlaying;
            if(IsPlaying) {
                OnReplayStart.Invoke();
                audioReplay?.Resume();
            }
            else {
                OnReplayPaused.Invoke();
                audioReplay?.Pause();
            }
            gestureReplay?.SetPlayState(IsPlaying);
            commentaryReplay?.TogglePlayState();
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

        public void DeleteSelection() {
            var commentary = Selection?.GetComponent<VRRecorder.Commentary.Commentary>();
            var intersection = Selection?.GetComponent<Intersection.Intersection>();
            Selection = null;
            if(commentary) commentary.Delete();
            if(intersection) intersection.Delete();
        }

        private void PlayNextFrame() {
            var eitherTrajectory = MotionDataUtils.GetEitherValidTrajectory(motionData);
            
            if(currentFrameIndex >= eitherTrajectory.Count) {
                if(IsLooping) {
                    JumpToTime(0);
                }
                else {
                    IsPlaying = false;
                    OnReplayFinished?.Invoke();
                    return;
                }
            }

            gestureReplay?.PlayKeyframe(motionData, currentFrameIndex);
            objectReplay?.PlayKeyframe(motionData, currentFrameIndex);
            eventReplay?.PlayKeyframe(motionData, currentFrameIndex);
            if(IsPlaying) audioReplay?.TryStartPlayingAudio(motionData, eitherTrajectory[currentFrameIndex].timestamp);
            if(IsPlaying) commentaryReplay?.TryStartPlayingCommentary(motionData, eitherTrajectory[currentFrameIndex].timestamp);

            ReplayTimeInSeconds = eitherTrajectory[currentFrameIndex].timestamp;
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;
            currentFrameIndex++;
        }

        public void JumpToTime(float normalizedTargetTime) {
            var frameIndexBeforeJumping = currentFrameIndex;
            
            // Get target frame index:
            // A faster method would be to estimate which keyframe is closest to the target time,
            // then search in both directions (time-wise) and abort as soon as the time delta is increasing again.
            var eitherTrajectory = MotionDataUtils.GetEitherValidTrajectory(motionData);
            var targetTime = normalizedTargetTime * clipLengthInSeconds;
            var minDelta = float.MaxValue;
            for(var i = 0; i < eitherTrajectory.Count; i++) {
                var delta = Mathf.Abs(eitherTrajectory[i].timestamp - targetTime);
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
            
            gestureReplay.PlayKeyframe(motionData, currentFrameIndex);
            objectReplay.PlayKeyframe(motionData, currentFrameIndex);
            eventReplay.JumpToFrameIndex(motionData, currentFrameIndex, frameIndexBeforeJumping);
            if(audioReplay) audioReplay.JumpToTime(targetTime, motionData, IsPlaying);
            LoadProperCommentaryAndJumpToTime(targetTime);
            
            PlayNextFrame();
        }

        public void SetOriginalAsActiveTrack() {
            if(!IntersectionIsActive) return;
            var shouldStartPlaying = IsPlaying != intersectionReplay.IsPlaying;
            if(intersectionReplay.IsPlaying) intersectionReplay.TogglePlayState();
            intersectionReplay.JumpToTime(0);
            IntersectionIsActive = false;
            if(shouldStartPlaying) TogglePlayState();
            Selection = null;
            audioReplay.Unmute();
            intersectionReplay.Mute();
        }
        
        public void SetIntersectionAsActiveTrack(float timestamp) {
            if(IntersectionIsActive) return;
            var shouldStartPlaying = intersectionReplay.IsPlaying != IsPlaying;
            if(IsPlaying) TogglePlayState();
            var normalizedTargetTime = timestamp / clipLengthInSeconds;
            JumpToTime(normalizedTargetTime);
            IntersectionIsActive = true;
            if(shouldStartPlaying) intersectionReplay.TogglePlayState();
            audioReplay.Mute();
            intersectionReplay.Unmute();
        }

        public void JumpToNextAnnotation() {
            if(motionData == null) return;
            if(IntersectionIsActive) SetOriginalAsActiveTrack();
            var timestamps = GetAnnotationTimestamps();
            var currentTimestamp = ReplayTimeInSeconds;
            
            foreach(var timestamp in timestamps) {
                if(timestamp > currentTimestamp) {
                    var targetIsIntersection = TryToPlayIntersection(timestamp);
                    if(!targetIsIntersection) {
                        var normalizedTargetTime = timestamp / clipLengthInSeconds;
                        JumpToTime(normalizedTargetTime);
                    }
                    return;
                }
            }
        }

        public void JumpToPreviousAnnotation() {
            if(motionData == null) return;
            if(IntersectionIsActive) SetOriginalAsActiveTrack();
            var timestamps = GetAnnotationTimestamps();
            var currentTimestamp = ReplayTimeInSeconds;
            
            for (var i = timestamps.Count - 1; i >= 0; i--) {
                if (timestamps[i] < currentTimestamp) {
                    var targetIsIntersection = TryToPlayIntersection(timestamps[i]);
                    if (!targetIsIntersection) {
                        var normalizedTargetTime = timestamps[i] / clipLengthInSeconds;
                        JumpToTime(normalizedTargetTime);
                    }
                    return;
                }
            }
        }

        private List<float> GetAnnotationTimestamps() {
            var timestamps = new List<float>();
            foreach(var commentary in motionData.commentaries) {
                timestamps.Add(commentary.timestamp);
            }
            
            foreach(var intersection in motionData.intersections) {
                timestamps.Add(intersection.timestamp);
            }

            foreach(var bookmark in motionData.bookmarks) {
                timestamps.Add(bookmark.timestamp);
            }

            return timestamps;
        }
        
        private bool TryToPlayIntersection(float timestamp) {
            if(intersectionReplay == null) return false;
            const float epsilon = 0.0001f;

            var intersectionData = motionData.intersections.FirstOrDefault(intersectionData => Math.Abs(intersectionData.timestamp - timestamp) < epsilon);
            if(intersectionData == null) return false;
            
            var correspondingAnnotation = intersectionUI.intersections.First(annotation => Math.Abs(annotation.timestamp - timestamp) < epsilon);
            intersectionReplay.LoadMotionDataFromFile(Path.Combine(FileUtils.GetRecordingsPath(), intersectionData.fileName));
            intersectionReplay.JumpToTime(0);
            SetIntersectionAsActiveTrack(timestamp);
            correspondingAnnotation.Select();
            return true;
        }

        private void LoadProperCommentaryAndJumpToTime(float targetTime) {
            if(!commentaryReplay) return;
            var playingCommentary = false;
            foreach(var commentary in motionData.commentaries) {
                var startTime = commentary.timestamp;
                var endTime = commentary.timestamp + commentary.durationInSeconds;
                if(targetTime >= startTime && targetTime <= endTime) {
                    playingCommentary = true;
                    var filePath = Path.Combine(FileUtils.GetRecordingsPath(), commentary.fileName);
                    commentaryReplay.LoadMotionDataFromFile(filePath);
                    var commentaryNormalizedTargetTime = (targetTime - startTime) / commentary.durationInSeconds;
                    commentaryReplay.SetPlayState(IsPlaying);
                    commentaryReplay.JumpToTime(commentaryNormalizedTargetTime);
                    break;
                }
            }

            if(!playingCommentary) {
                commentaryReplay.Unload();
            }
        }
    }
}