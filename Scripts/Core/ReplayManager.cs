using System;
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
        private Metadata metadata;
        private FixedFrameTime fixedFrameTime;
        private string loadedFilePath;
        private int currentFrameIndex;
        public bool IsPlaybackReady => _playbackReady;
        private bool _playbackReady;
        private Coroutine _prepareCoroutine;

        private void Start() {
            UpdateActivePlayers();
        }
        
        private void Update() {
            if (Reader != null && metadata != null) {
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

        public void SetMotionData(Metadata data, string filePath, StreamingRecordingReader newReader = null) {
            // Dispose old reader if we're getting a new one
            if (newReader != null && Reader != null && Reader != newReader) {
                Reader.Dispose();
            }
            if (newReader != null) {
                Reader = newReader;
            }

            metadata = data;
            loadedFilePath = filePath;
            ClipLengthInSeconds = MotionDataUtils.GetEffectiveClipLength(data);
            eventReplay.SetReader(Reader);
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
            if(Reader == null || metadata == null) return;
            
            Reader.RefreshMetadata();
            
            ClipLengthInSeconds = MotionDataUtils.GetEffectiveClipLength(metadata);

            foreach(var player in activePlayers) {
                player.Init(metadata);
            }
        }

        public void Play() {
            if (metadata == null) return;
            Debug.Log($"[SYNC] ReplayManager.Play() called, t={Time.realtimeSinceStartup:F4}");
            var clipFinished = currentFrameIndex >= metadata.totalFrameCount;
            if(clipFinished) JumpToTime(0);

            var targetNormalizedReplayTime = NormalizedReplayTime;

            savegameManager.LoadSave(metadata.savegameId, () => {
                ResetReplayTime();
                JumpToTime(targetNormalizedReplayTime);
                OnReplayStart.Invoke();

                if (_prepareCoroutine != null) StopCoroutine(_prepareCoroutine);
                _playbackReady = false;
                _prepareCoroutine = StartCoroutine(PrepareAndStartPlayback());
            });
        }

        private IEnumerator PrepareAndStartPlayback() {
            var t0 = Time.realtimeSinceStartup;
            Debug.Log($"[SYNC] PrepareAndStartPlayback BEGIN t={t0:F4}");

            // Wait until the initial frame data is loaded
            if (Reader != null) {
                while (!Reader.IsReadyForPlayback(currentFrameIndex, ReplayTimeInSeconds)) {
                    yield return null;
                }
            }
            Debug.Log($"[SYNC] Reader ready, dt={Time.realtimeSinceStartup - t0:F4}s");

            foreach(var player in activePlayers) {
                player.StartReplay(metadata);
            }
            Debug.Log($"[SYNC] All StartReplay called, dt={Time.realtimeSinceStartup - t0:F4}s");

            // Wait for all players to be ready (e.g. audio buffering)
            float syncTimeout = 2f;
            while (syncTimeout > 0) {
                bool allReady = true;
                foreach (var player in activePlayers) {
                    if (!player.IsReady) {
                        allReady = false;
                        break;
                    }
                }
                if (allReady) break;
                syncTimeout -= Time.deltaTime;
                yield return null;
            }
            Debug.Log($"[SYNC] All players ready (timeout remaining={syncTimeout:F2}), dt={Time.realtimeSinceStartup - t0:F4}s");

            // Synchronized start: all players begin in the same frame
            foreach (var player in activePlayers) {
                player.BeginPlayback();
            }
            Debug.Log($"[SYNC] BeginPlayback called on all players, dt={Time.realtimeSinceStartup - t0:F4}s");
            _playbackReady = true;
            _prepareCoroutine = null;
        }

        public void Pause() {
            OnReplayPaused.Invoke();
            
            foreach(var player in activePlayers) {
                player.Pause();
            }
        }
        
        public Metadata GetMotionData() => metadata;
        
        public string GetLoadedFilePath() => loadedFilePath;
        
        public void ToggleIsLooping() => IsLooping = !IsLooping;

        private bool _loggedFirstFrame;
        private void PlayNextFrame() {
            if (metadata == null) return;
            if (!_loggedFirstFrame) {
                _loggedFirstFrame = true;
                Debug.Log($"[SYNC] PlayNextFrame: FIRST frame played, frameIdx={currentFrameIndex}, t={Time.realtimeSinceStartup:F4}");
            }

            var isWithinOriginalFrames = currentFrameIndex < metadata.totalFrameCount;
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
                    var lastFrameIndex = metadata.totalFrameCount - 1;
                    var frameDuration = 1f / metadata.framesPerSecond;
                    ReplayTimeInSeconds += frameDuration;
                    NormalizedReplayTime = ReplayTimeInSeconds / ClipLengthInSeconds;
                    
                    int localIdx = -1;
                    var batch = Reader?.GetBatchForFrame(lastFrameIndex, null, out localIdx);
                    
                    var tempCopyOfActivePlayers = new List<Player>(activePlayers);
                    foreach(var player in tempCopyOfActivePlayers) {
                        player.EvaluateNextKeyframe(metadata, lastFrameIndex);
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
            var currentBatch = Reader?.GetBatchForFrame(currentFrameIndex, null, out currentLocalIdx);
            
            var tempCopyOfActivePlayersNormal = new List<Player>(activePlayers);
            foreach(var player in tempCopyOfActivePlayersNormal) {
                player.EvaluateNextKeyframe(metadata, currentFrameIndex);
            }
            
            if (currentBatch != null) {
                foreach(var player in activePlayers) {
                    player.PlayNextKeyframe(currentBatch, currentLocalIdx);
                }
            }

            ReplayTimeInSeconds = MotionDataUtils.GetTimestampForIndex(metadata, currentFrameIndex);
            NormalizedReplayTime = ReplayTimeInSeconds / ClipLengthInSeconds;
            Reader?.SetPlaybackPosition(ReplayTimeInSeconds);
            
            currentFrameIndex++;
        }

        public void JumpToTime(float normalizedTargetTime) {
            if(metadata == null) return;
            var frameIndexBeforeJumping = currentFrameIndex;

            var targetTime = normalizedTargetTime * ClipLengthInSeconds;
            currentFrameIndex = Mathf.Clamp((int)(targetTime * metadata.framesPerSecond), 0, metadata.totalFrameCount - 1);

            if(currentFrameIndex == frameIndexBeforeJumping) {
                return;
            }

            ReplayTimeInSeconds = (Reader?.GetFrame(currentFrameIndex))?.timestamp ?? currentFrameIndex / (float)metadata.framesPerSecond;
            NormalizedReplayTime = ReplayTimeInSeconds / ClipLengthInSeconds;
            Reader?.SetPlaybackPosition(ReplayTimeInSeconds);

            // If streaming and target frame not loaded, pause until ready
            if (Reader != null && !Reader.IsReadyForPlayback(currentFrameIndex, ReplayTimeInSeconds)) {
                _playbackReady = false;
                if (_prepareCoroutine != null) StopCoroutine(_prepareCoroutine);
                _prepareCoroutine = StartCoroutine(WaitForSeekReady());
            }
            
            var tempCopyOfActivePlayers = new List<Player>(activePlayers);
            foreach(var player in tempCopyOfActivePlayers) {
                player.EvaluateKeyframeAtIndex(metadata, currentFrameIndex);
            }
            
            Func<int, Frame?> getFrame = Reader != null ? idx => Reader.GetFrame(idx) : _ => null;
            foreach(var player in activePlayers) {
                player.JumpToKeyframeAtIndex(currentFrameIndex, frameIndexBeforeJumping, getFrame);
            }

            OnJumpToTime?.Invoke();

            var jumpedToLastTimestampInClip = currentFrameIndex >= metadata.totalFrameCount - 1;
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
            if (metadata == null) return 0;
            var clampedFrameIndex = Mathf.Clamp(currentFrameIndex - 1, 0, metadata.totalFrameCount - 1);
            return (Reader?.GetFrame(clampedFrameIndex))?.timestamp ?? clampedFrameIndex / (float)metadata.framesPerSecond;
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
            _loggedFirstFrame = false;
        }
    }
}
