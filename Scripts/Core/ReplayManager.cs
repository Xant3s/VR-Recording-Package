using System.Collections;
using System.Collections.Generic;
using CommentaryMode;
using Core;
using VRRecorder.AudioRecording;
using VRRecorder.Binary;
using VRRecorder.EventRecording;
using UnityEngine;
using UnityEngine.Events;
using VRRecorder.GestureRecording;
using VRRecorder.ObjectRecording;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class ReplayManager : MonoBehaviour {
        [SerializeField] private SavegameManagerAdapter savegameManager;
        [SerializeField] private GestureReplay gestureReplay;
        [SerializeField] private GestureReplay insertionGestureReplay;
        [SerializeField] private ObjectReplay objectReplay;
        [SerializeField] private EventReplay eventReplay;
        [SerializeField] private CommentaryReplay commentaryReplay;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private RecordingIndicatorUI recordingIndicatorUI;

        [HideInInspector] public UnityEvent OnReplayStart = new();
        [HideInInspector] public UnityEvent OnReplayPaused = new();
        [HideInInspector] public UnityEvent OnReplayFinished = new();
        [HideInInspector] public UnityEvent OnJumpToTime = new();

        public ReplayConfiguration ReplayConfiguration { get; private set; } = ReplayConfiguration.DefaultConfiguration();

        public bool IsLooping { get; protected set; }

        public float NormalizedReplayTime { get; private set; }
        public float ReplayTimeInSeconds { get; private set; }

        public float ClipLengthInSeconds { get; private set; }

        /// <summary>
        /// The streaming reader for the currently loaded recording.
        /// </summary>
        public StreamingRecordingReader Reader { get; private set; }
        
        private readonly List<Player> activePlayers = new();
        private MotionData motionData;
        private FixedFrameTime fixedFrameTime;
        private string loadedFilePath;
        private int currentFrameIndex;
        private bool _playbackReady;
        private Coroutine _prepareCoroutine;

        private void Start() {
            UpdateActivePlayers();
        }
        
        private void Update() {
            if (Reader != null && motionData != null) {
                Reader.SetPlaybackPosition(ReplayTimeInSeconds);
            }

            if(GlobalStateMachine.Instance.IsPlaying && _playbackReady) {
                fixedFrameTime.Update();
            }
        }

        private void OnDestroy() {
            Reader?.Dispose();
            Reader = null;
        }
        
        public void SetReplayConfiguration(ReplayConfiguration newConfig) {
            ReplayConfiguration = newConfig;
            UpdateActivePlayers();
        }

        public void SetMotionData(MotionData data, string filePath, StreamingRecordingReader newReader = null) {
            // Dispose old reader if we're getting a new one
            if (newReader != null && Reader != null && Reader != newReader) {
                Reader.Dispose();
            }
            if (newReader != null) {
                Reader = newReader;
            }

            motionData = data;
            loadedFilePath = filePath;
            ClipLengthInSeconds = MotionDataUtils.GetEffectiveClipLength(data);
            ResetReplayTime();

            if(data == null) {
                fixedFrameTime = null;
                return;
            }
            
            fixedFrameTime = new FixedFrameTime(data.framesPerSecond);
            fixedFrameTime.SetCallback(PlayNextFrame);

            foreach(var player in activePlayers) {
                player.Init(data);
            }
        }

        /// <summary>
        /// Refresh metadata from disk without reloading the entire recording.
        /// Used after saving an annotation (commentary/insertion).
        /// </summary>
        public void RefreshMetadata() {
            if(Reader == null || motionData == null) return;
            
            Reader.RefreshMetadata();
            
            ClipLengthInSeconds = MotionDataUtils.GetEffectiveClipLength(motionData);

            foreach(var player in activePlayers) {
                player.Init(motionData);
            }
        }

        public void Play() {
            if (motionData == null) return;
            var clipFinished = currentFrameIndex >= motionData.totalFrameCount;
            if(clipFinished) JumpToTime(0);

            var targetNormalizedReplayTime = NormalizedReplayTime;

            savegameManager.LoadSave(motionData.savegameId, () => {
                ResetReplayTime();
                JumpToTime(targetNormalizedReplayTime);
                OnReplayStart.Invoke();

                if (_prepareCoroutine != null) StopCoroutine(_prepareCoroutine);
                _playbackReady = false;
                _prepareCoroutine = StartCoroutine(PrepareAndStartPlayback());
            });
        }

        private IEnumerator PrepareAndStartPlayback() {
            foreach(var player in activePlayers) {
                player.StartReplay(motionData);
            }

            // Wait until the initial frame data is loaded
            if (Reader != null) {
                while (!Reader.IsReadyForPlayback(currentFrameIndex, ReplayTimeInSeconds)) {
                    yield return null;
                }
            }

            _playbackReady = true;
            _prepareCoroutine = null;
        }

        public void Pause() {
            OnReplayPaused.Invoke();
            
            foreach(var player in activePlayers) {
                player.Pause();
            }
        }
        
        public MotionData GetMotionData() => motionData;
        
        public string GetLoadedFilePath() => loadedFilePath;
        
        public void ToggleIsLooping() => IsLooping = !IsLooping;

        private void PlayNextFrame() {
            if (motionData == null) return;

            var isWithinOriginalFrames = currentFrameIndex < motionData.totalFrameCount;
            var isBeyondOriginalFrames = !isWithinOriginalFrames;
            var isBeyondEffectiveClipLength = ReplayTimeInSeconds >= ClipLengthInSeconds;

            if(isBeyondOriginalFrames) {
                if(IsLooping) {
                    JumpToTime(0);
                }
                else if(GlobalStateMachine.Instance.State == GlobalState.RecordingCommentary) {
                    return;
                }
                else if(isBeyondEffectiveClipLength) {
                    OnReplayFinished?.Invoke();
                    
                    foreach(var player in activePlayers) {
                        player.StopReplay();
                    }
                    
                    GlobalStateMachine.Instance.FinishedPlaying();
                    return;
                }
                else {
                    var lastFrameIndex = motionData.totalFrameCount - 1;
                    var frameDuration = 1f / motionData.framesPerSecond;
                    ReplayTimeInSeconds += frameDuration;
                    NormalizedReplayTime = ReplayTimeInSeconds / ClipLengthInSeconds;
                    
                    int localIdx = -1;
                    var batch = Reader?.GetBatchForFrame(lastFrameIndex, out localIdx);
                    
                    var tempCopyOfActivePlayers = new List<Player>(activePlayers);
                    foreach(var player in tempCopyOfActivePlayers) {
                        player.EvaluateNextKeyframe(motionData, lastFrameIndex);
                    }
                    if (batch != null) {
                        foreach(var player in activePlayers) {
                            player.PlayNextKeyframe(batch, localIdx);
                        }
                    }
                    return;
                }
            }
            
            int currentLocalIdx = -1;
            var currentBatch = Reader?.GetBatchForFrame(currentFrameIndex, out currentLocalIdx);
            
            var tempCopyOfActivePlayersNormal = new List<Player>(activePlayers);
            foreach(var player in tempCopyOfActivePlayersNormal) {
                player.EvaluateNextKeyframe(motionData, currentFrameIndex);
            }
            
            if (currentBatch != null) {
                foreach(var player in activePlayers) {
                    player.PlayNextKeyframe(currentBatch, currentLocalIdx);
                }
            }

            ReplayTimeInSeconds = MotionDataUtils.GetTimestampForIndex(motionData, currentFrameIndex);
            NormalizedReplayTime = ReplayTimeInSeconds / ClipLengthInSeconds;
            currentFrameIndex++;
        }

        public void JumpToTime(float normalizedTargetTime) {
            if(motionData == null) return;
            var frameIndexBeforeJumping = currentFrameIndex;

            var targetTime = normalizedTargetTime * ClipLengthInSeconds;
            currentFrameIndex = Mathf.Clamp((int)(targetTime * motionData.framesPerSecond), 0, motionData.totalFrameCount - 1);

            if(currentFrameIndex == frameIndexBeforeJumping) {
                return;
            }

            ReplayTimeInSeconds = Reader?.GetFrame(currentFrameIndex)?.timestamp ?? currentFrameIndex / (float)motionData.framesPerSecond;
            NormalizedReplayTime = ReplayTimeInSeconds / ClipLengthInSeconds;

            // If streaming and target frame not loaded, pause until ready
            if (Reader != null && !Reader.IsReadyForPlayback(currentFrameIndex, ReplayTimeInSeconds)) {
                _playbackReady = false;
                if (_prepareCoroutine != null) StopCoroutine(_prepareCoroutine);
                _prepareCoroutine = StartCoroutine(WaitForSeekReady());
            }
            
            var tempCopyOfActivePlayers = new List<Player>(activePlayers);
            foreach(var player in tempCopyOfActivePlayers) {
                player.EvaluateKeyframeAtIndex(motionData, currentFrameIndex);
            }
            
            foreach(var player in activePlayers) {
                player.JumpToKeyframeAtIndex(currentFrameIndex, frameIndexBeforeJumping, Reader != null ? Reader.GetFrame : _ => null);
            }

            OnJumpToTime?.Invoke();

            var jumpedToLastTimestampInClip = currentFrameIndex >= motionData.totalFrameCount - 1;
            if(jumpedToLastTimestampInClip && !IsLooping) {
                OnReplayFinished?.Invoke();
                
                foreach(var player in activePlayers) {
                    player.StopReplay();
                }
            }
            
            currentFrameIndex++;
        }

        private IEnumerator WaitForSeekReady() {
            while (Reader != null && !Reader.IsReadyForPlayback(currentFrameIndex, ReplayTimeInSeconds)) {
                yield return null;
            }
            _playbackReady = true;
            _prepareCoroutine = null;
        }

        public float GetCurrentTimestamp() {
            if (motionData == null) return 0;
            var clampedFrameIndex = Mathf.Clamp(currentFrameIndex - 1, 0, motionData.totalFrameCount - 1);
            return Reader?.GetFrame(clampedFrameIndex)?.timestamp ?? clampedFrameIndex / (float)motionData.framesPerSecond;
        }

        private void UpdateActivePlayers() {
            activePlayers.Clear();
            if(ReplayConfiguration.replayObjects) activePlayers.Add(objectReplay);
            if(ReplayConfiguration.replayEvents) activePlayers.Add(eventReplay);
            if(ReplayConfiguration.replayGestures) activePlayers.Add(gestureReplay);
            if(ReplayConfiguration.replayCommentary) activePlayers.Add(commentaryReplay);
            if(ReplayConfiguration.replayInsertionGestures) activePlayers.Add(insertionGestureReplay);
            if(ReplayConfiguration.replayAudio) activePlayers.Add(audioReplay);
        }
        
        private void ResetReplayTime() {
            currentFrameIndex = 0;
            ReplayTimeInSeconds = 0;
            NormalizedReplayTime = 0;
            _playbackReady = false;
        }
    }
}
