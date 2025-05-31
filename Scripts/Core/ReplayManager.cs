using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VRRecorder.Bookmarks;
using VRRecorder.EventRecording;
using UnityEngine;
using UnityEngine.Events;
using VRRecorder.AudioRecording;
using VRRecorder.Commentary;
using VRRecorder.GestureRecording;
using VRRecorder.Insertion;
using VRRecorder.ObjectRecording;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class ReplayManager : MonoBehaviour {
        [SerializeField] private SavegameManagerAdapter savegameManager;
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
        [HideInInspector] public UnityEvent OnJumpToTime;
        
        public bool IsPlaying { get; protected set; }
        public bool IsLooping { get; protected set; }

        public bool InsertionIsActive { get; set; }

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

        private static ReplayManager instance;
        private readonly ObjectReplay objectReplay = new();
        private EventReplay eventReplay;
        private BookmarkReplay bookmarkReplay;
        private CommentaryUI commentaryUI;
        private CommentaryReplay commentaryReplay;
        private InsertionReplay insertionReplay;
        private InsertionUI insertionUI;
        private ReplayUI replayUI;
        private MotionData motionData;
        private FixedFrameTime fixedFrameTime;
        private GameObject selection;
        private string loadedFilePath;
        private float clipLengthInSeconds;
        private int currentFrameIndex;


        private void Awake() {
            // if(!instance) {
            //     instance = this;
            //     DontDestroyOnLoad(gameObject);
            // }
            // else {
            //     Destroy(gameObject);
            //     return;
            // }
            
            eventReplay = FindObjectOfType<EventReplay>();
            bookmarkReplay = FindObjectOfType<BookmarkReplay>();
            commentaryUI = FindObjectOfType<CommentaryUI>();
            commentaryReplay = FindObjectOfType<CommentaryReplay>();
            insertionReplay = FindObjectOfType<InsertionReplay>();
            insertionUI = FindObjectOfType<InsertionUI>();
            replayUI = FindObjectOfType<ReplayUI>();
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

        private void OnDestroy() {
            FileUtils.ClearAuxiliaryFiles();
        }

        public void LoadMotionDataFromRecFile(string filePath) {
            FileUtils.ClearAuxiliaryFiles();
            FileUtils.ExtractRecFile(filePath);
            LoadMotionDataFromFile(filePath);
            savegameManager?.LoadSave(motionData.savegameId);
        }

        public void LoadMotionDataFromFile(string filePath) {
            if(filePath.EndsWith(".rec")) filePath = filePath.Substring(0, filePath.Length - ".rec".Length) + ".json";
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
            insertionReplay?.SetRecordedTransforms(recordTransforms);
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
            if(insertionUI != null) {
                insertionUI.ClearAnnotations();
                insertionUI.CreateAnnotations(motionData);
            }
        }
        
        public void TogglePlayState() {
            if(InsertionIsActive) return;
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
                if(Path.GetExtension(file) != ".rec") continue;
                replayClipNames.Add(Path.GetFileNameWithoutExtension(file));
            }
            return replayClipNames;
        }

        public void DeleteSelection() {
            var commentary = Selection?.GetComponent<VRRecorder.Commentary.Commentary>();
            var insertion = Selection?.GetComponent<Insertion.Insertion>();
            Selection = null;
            if(commentary) commentary.Delete();
            if(insertion) insertion.Delete();
            if(!commentary && !insertion) {
                // no selection, delete current recording
                replayUI.UnselectRecording();
                var filePath = loadedFilePath.Replace(".json", ".rec");
                if(File.Exists(filePath)) File.Delete(filePath);
                motionData = null;
                loadedFilePath = null;
                replayUI.PopulateReplayClipDropdown();
            }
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

            var currentTimestamp = eitherTrajectory[currentFrameIndex].timestamp;
            gestureReplay?.PlayKeyframe(motionData, currentFrameIndex);
            objectReplay?.PlayKeyframe(motionData, currentFrameIndex);
            eventReplay?.PlayKeyframe(motionData, currentTimestamp);
            audioReplay?.TryStartPlayingAudio(motionData, currentTimestamp, IsPlaying);
            if(IsPlaying) commentaryReplay?.TryStartPlayingCommentary(motionData, currentTimestamp);

            ReplayTimeInSeconds = currentTimestamp;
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
            
            ReplayTimeInSeconds = eitherTrajectory[currentFrameIndex].timestamp;
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;
            
            gestureReplay.PlayKeyframe(motionData, currentFrameIndex);
            objectReplay.PlayKeyframe(motionData, currentFrameIndex);
            eventReplay.JumpToFrameIndex(motionData, currentFrameIndex, frameIndexBeforeJumping);
            if(audioReplay) audioReplay.JumpToTime(targetTime, motionData, IsPlaying);
            LoadProperCommentaryAndJumpToTime(targetTime);
            
            PlayNextFrame();
            OnJumpToTime?.Invoke();
        }

        public void SetOriginalAsActiveTrack() {
            if(!InsertionIsActive) return;
            var shouldStartPlaying = IsPlaying != insertionReplay.IsPlaying;
            if(insertionReplay.IsPlaying) insertionReplay.TogglePlayState();
            InsertionIsActive = false;
            if(shouldStartPlaying) TogglePlayState();
            Selection = null;
            audioReplay.Unmute();
            insertionReplay.Mute();
        }
        
        public void SetInsertionAsActiveTrack(float timestamp) {
            if(InsertionIsActive) return;
            var shouldStartPlaying = insertionReplay.IsPlaying != IsPlaying;
            if(IsPlaying) TogglePlayState();
            var normalizedTargetTime = timestamp / clipLengthInSeconds;
            JumpToTime(normalizedTargetTime);
            InsertionIsActive = true;
            if(shouldStartPlaying) insertionReplay.TogglePlayState();
            audioReplay.Mute();
            insertionReplay.Unmute();
        }

        public void JumpToNextAnnotation() {
            if(motionData == null) return;
            if(InsertionIsActive) SetOriginalAsActiveTrack();
            var timestamps = GetAnnotationTimestamps();
            var currentTimestamp = ReplayTimeInSeconds;
            
            foreach(var timestamp in timestamps) {
                if(timestamp > currentTimestamp) {
                    var targetIsInsertion = TryToPlayInsertion(timestamp);
                    if(!targetIsInsertion) {
                        var normalizedTargetTime = timestamp / clipLengthInSeconds;
                        JumpToTime(normalizedTargetTime);
                    }
                    return;
                }
            }
        }

        public void JumpToPreviousAnnotation() {
            if(motionData == null) return;
            if(InsertionIsActive) SetOriginalAsActiveTrack();
            var timestamps = GetAnnotationTimestamps();
            var currentTimestamp = ReplayTimeInSeconds;
            
            for (var i = timestamps.Count - 1; i >= 0; i--) {
                if (timestamps[i] < currentTimestamp) {
                    var targetIsInsertion = TryToPlayInsertion(timestamps[i]);
                    if (!targetIsInsertion) {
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
            
            foreach(var insertion in motionData.insertions) {
                timestamps.Add(insertion.timestamp);
            }

            foreach(var bookmark in motionData.bookmarks) {
                timestamps.Add(bookmark.timestamp);
            }

            timestamps.Sort();
            
            return timestamps;
        }
        
        private bool TryToPlayInsertion(float timestamp) {
            if(insertionReplay == null) return false;
            const float epsilon = 0.0001f;

            var insertionData = motionData.insertions.FirstOrDefault(insertionData => Math.Abs(insertionData.timestamp - timestamp) < epsilon);
            if(insertionData == null) return false;
            
            var correspondingAnnotation = insertionUI.insertions.First(annotation => Math.Abs(annotation.Timestamp - timestamp) < epsilon);
            insertionReplay.LoadMotionDataFromFile(Path.Combine(FileUtils.GetRecordingsPath(), insertionData.fileName));
            insertionReplay.JumpToTime(0);
            SetInsertionAsActiveTrack(timestamp);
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