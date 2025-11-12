using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using VRRecorder.Bookmarks;
using VRRecorder.EventRecording;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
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
        [SerializeField] private ObjectReplay objectReplay;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private BookmarkReplay bookmarkReplay;
        [SerializeField] private CommentaryUI commentaryUI;
        [SerializeField] private InsertionUI insertionUI;
        [SerializeField] private RecordingIndicatorUI recordingIndicatorUI;
        [SerializeField] private TextAsset initialReplayClip;
        [SerializeField] private float speed = 1;
        [SerializeField][Range(0, 1)] private float normalizedStartTime;
        [SerializeField] private InputActionProperty toggleReplayModeButton;
        [SerializeField] private ActionBasedController[] XRInteractionControllers;

        [HideInInspector] public UnityEvent<ReplayModeEventOptions> OnEnableReplayMode;
        [HideInInspector] public UnityEvent<ReplayModeEventOptions> OnDisableReplayMode;
        [HideInInspector] public UnityEvent OnReplayStart;
        [HideInInspector] public UnityEvent OnReplayPaused;
        [HideInInspector] public UnityEvent OnReplayFinished;
        [HideInInspector] public UnityEvent OnSelectionChanged;
        [HideInInspector] public UnityEvent OnJumpToTime;

        public PlaybackState State { get; private set; } = PlaybackState.Idle;
        public bool IsLooping { get; protected set; }

        public bool InsertionIsActive { get; private set; }

        public float NormalizedReplayTime { get; private set; }
        public float ReplayTimeInSeconds { get; private set; } 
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

        public bool ReplayModeEnabled {
            get => replayModeEnabled;
            set {
                replayModeEnabled = value;
                if(value) OnEnableReplayMode?.Invoke(new ReplayModeEventOptions {isUsingReplayUI = true});
                else OnDisableReplayMode?.Invoke(new ReplayModeEventOptions{isUsingReplayUI = true});
                if(IsPlaying) TogglePlayState();
                SetInteractionsAllowed(!value);
            }
        }

        private static ReplayManager instance;
        private EventReplay eventReplay;
        private CommentaryReplay commentaryReplay;
        private InsertionReplay insertionReplay;
        private ReplayUI replayUI;
        private MotionData motionData;
        private FixedFrameTime fixedFrameTime;
        private GameObject selection;
        private string loadedFilePath;
        private float clipLengthInSeconds;
        private int currentFrameIndex;
        private bool replayModeEnabled;
        private bool isReplayingGuidance;


        private void Awake() {
            eventReplay = FindObjectOfType<EventReplay>();
            commentaryReplay = FindObjectOfType<CommentaryReplay>();
            insertionReplay = FindObjectOfType<InsertionReplay>();
            replayUI = FindObjectOfType<ReplayUI>();
            var timeSlider = FindObjectOfType<ReplayUI>()?.timeSlider;
            timeSlider?.onValueChanged.AddListener(JumpToTime);
            timeSlider?.GetComponent<PointerUpHandler>()?.onPointerUp.AddListener(SetOriginalAsActiveTrack);
        }
        
        private void Start() {
            toggleReplayModeButton.action.Enable();
            toggleReplayModeButton.action.performed += _ => {
                if(isReplayingGuidance) {
                    recordingIndicatorUI.OnBlockRecording();
                    return;
                }
                ReplayModeEnabled = !ReplayModeEnabled;
            };
            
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

        private void OnApplicationPause(bool pauseStatus) {
            #if !UNITY_EDITOR
            if(pauseStatus) FileUtils.ClearAuxiliaryFiles();
            else if(loadedFilePath != null) FileUtils.ExtractRecFile(loadedFilePath);
            #endif
        }

        public void LoadMotionDataFromRecFile(string filePath) {
            FileUtils.ClearAuxiliaryFiles();
            FileUtils.ExtractRecFile(filePath);
            LoadMotionDataFromFile(filePath);
        }

        public void LoadMotionDataFromFile(string filePath) {
            if(filePath.EndsWith(".rec")) filePath = filePath.Substring(0, filePath.Length - ".rec".Length) + ".json";
            loadedFilePath = filePath;
            var clip = File.ReadAllText(filePath);
            SetMotionData(JsonConvert.DeserializeObject<MotionData>(clip));
        }

        public void SetMotionData(MotionData motionData) {
            this.motionData = motionData;
            clipLengthInSeconds = motionData.clipLengthInSeconds;
            currentFrameIndex = 0;
            ReplayTimeInSeconds = 0;
            NormalizedReplayTime = 0;
            fixedFrameTime = new FixedFrameTime(motionData.framesPerSecond);
            fixedFrameTime.SetCallback(PlayNextFrame);
            fixedFrameTime.speed = speed;
            objectReplay?.Init(motionData);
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
        
        public bool IsPlaying => State == PlaybackState.Playing;
        
        public void TogglePlayState() {
            if(InsertionIsActive) return;
            if(GlobalStateMachine.Instance.State != GlobalState.PlayingGuidanceRecording) GlobalStateMachine.Instance.UserWantsToToggleReplay();
            var clipFinished = currentFrameIndex >= motionData.totalFrameCount;
            if(clipFinished) JumpToTime(0);
            State = State == PlaybackState.Playing ? PlaybackState.Paused : PlaybackState.Playing;
            if(IsPlaying) {
                var targetNormalizedReplayTime = NormalizedReplayTime;
                savegameManager.LoadSave(motionData.savegameId, () => {
                    currentFrameIndex = 0;
                    NormalizedReplayTime = 0;
                    ReplayTimeInSeconds = 0;
                    JumpToTime(targetNormalizedReplayTime);
                    OnReplayStart.Invoke();
                    audioReplay?.Resume();
                });
            }
            else {
                OnReplayPaused.Invoke();
                audioReplay?.Pause();
            }
            gestureReplay?.SetPlayState(IsPlaying);
            if(commentaryReplay.IsPlaying) commentaryReplay?.TogglePlayState();
        }

        public void PauseReplay() {
            State = PlaybackState.Paused;
            OnReplayPaused.Invoke();
            audioReplay?.Pause();
            gestureReplay?.SetPlayState(false);
            if(commentaryReplay.IsPlaying) commentaryReplay?.TogglePlayState();
        }
        
        public void StartGuidanceReplay() {
            GlobalStateMachine.Instance.UserWantsToToggleGuidanceReplay();
            isReplayingGuidance = true;
            replayModeEnabled = true;
            OnEnableReplayMode?.Invoke(new ReplayModeEventOptions {isUsingReplayUI = false});
            if(IsPlaying) TogglePlayState();
            SetInteractionsAllowed(false);            
            TogglePlayState();
        }

        public void StopGuidanceReplay() {
            isReplayingGuidance = false;
            replayModeEnabled = false;
            OnDisableReplayMode?.Invoke(new ReplayModeEventOptions{isUsingReplayUI = false});
            if(IsPlaying) TogglePlayState();
            SetInteractionsAllowed(true);     
            GlobalStateMachine.Instance.UserWantsToToggleGuidanceReplay();
        }
        
        public bool HasInitialReplayClip() => initialReplayClip != null;
        
        public MotionData GetMotionData() => motionData;
        
        public string GetLoadedFilePath() => loadedFilePath;
        
        public void ToggleIsLooping() => IsLooping = !IsLooping;
        
        public static List<string> GetReplayClipNames() {
            var recordingsPath = FileUtils.GetRecordingsPath();
            Directory.CreateDirectory(recordingsPath);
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
            if(currentFrameIndex >= motionData.totalFrameCount) {
                if(IsLooping) {
                    JumpToTime(0);
                }
                else {
                    State = PlaybackState.Idle;
                    gestureReplay?.SetPlayState(false);
                    OnReplayFinished?.Invoke();
                    return;
                }
            }

            var allTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);
            var currentTimestamp = allTimestamps[currentFrameIndex];
            gestureReplay?.PlayKeyframe(motionData, currentFrameIndex);
            objectReplay?.PlayNextFrame(currentTimestamp);
            eventReplay?.PlayKeyframeAtTimestamp(motionData, currentTimestamp);
            audioReplay?.TryStartPlayingAudio(motionData, currentTimestamp, IsPlaying);
            if(IsPlaying) commentaryReplay?.TryStartPlayingCommentary(motionData, currentTimestamp);

            ReplayTimeInSeconds = currentTimestamp;
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;
            currentFrameIndex++;
        }

        public void JumpToTime(float normalizedTargetTime) {
            var frameIndexBeforeJumping = currentFrameIndex;
            var allTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);

            // Get target frame index:
            // A faster method would be to estimate which keyframe is closest to the target time,
            // then search in both directions (time-wise) and abort as soon as the time delta is increasing again.
            var targetTime = normalizedTargetTime * clipLengthInSeconds;
            var minDelta = float.MaxValue;
            for(var i = 0; i < motionData.totalFrameCount; i++) {
                var delta = Mathf.Abs(allTimestamps[i] - targetTime);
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
            
            ReplayTimeInSeconds = allTimestamps[currentFrameIndex];
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;
            
            gestureReplay.PlayKeyframe(motionData, currentFrameIndex);
            objectReplay.PlayKeyframeAtTime(ReplayTimeInSeconds);
            eventReplay.JumpToFrameIndex(motionData, currentFrameIndex, frameIndexBeforeJumping);
            if(audioReplay) audioReplay.JumpToTime(targetTime, motionData, IsPlaying);
            LoadProperCommentaryAndJumpToTime(targetTime);
            
            OnJumpToTime?.Invoke();

            var jumpedToLastTimestampInClip = currentFrameIndex >= motionData.totalFrameCount - 1;
            if(jumpedToLastTimestampInClip && !IsLooping) {
                State = PlaybackState.Idle;
                gestureReplay?.SetPlayState(false);
                OnReplayFinished?.Invoke();
            }
            
            currentFrameIndex++;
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
            if(InsertionIsActive) {
                SetOriginalAsActiveTrack();
                return;
            }
            var timestamps = GetAnnotationTimestamps();
            var allTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);
            var clampedFrameIndex = Mathf.Clamp(currentFrameIndex -1, 0, motionData.totalFrameCount - 1); // Frame index points to the next frame to replay, so we need to subtract 1 to get the current frame.
            var currentTimestamp = allTimestamps[clampedFrameIndex];
            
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
            var allTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);
            var clampedFrameIndex = Mathf.Clamp(currentFrameIndex -1, 0, motionData.totalFrameCount - 1); // Frame index points to the next frame to replay, so we need to subtract 1 to get the current frame.
            var currentTimestamp = allTimestamps[clampedFrameIndex];
            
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
            
            timestamps.Add(motionData.firstFrameTimestamp);
            timestamps.Add(motionData.lastFrameTimestamp);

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
            correspondingAnnotation.transform.SetAsLastSibling();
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
        
        private void SetInteractionsAllowed(bool value) {
            foreach(var controller in XRInteractionControllers) {
                controller.enableInputActions = value;
            }
        }
    }
}