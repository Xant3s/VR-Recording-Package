using System.Collections;
using System.Collections.Generic;
using CommentaryMode;
using Core;
using VRRecorder.EventRecording;
using UnityEngine;
using UnityEngine.Events;
using VRRecorder.AudioRecording;
using VRRecorder.GestureRecording;
using VRRecorder.ObjectRecording;
using VRRecorder.Binary;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class ReplayManager : MonoBehaviour {
        [SerializeField] private SavegameManagerAdapter savegameManager;
        [SerializeField] private GestureReplay gestureReplay;
        [SerializeField] private GestureReplay insertionGestureReplay;
        [SerializeField] private ObjectReplay objectReplay;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private EventReplay eventReplay;
        [SerializeField] private CommentaryReplay commentaryReplay;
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
        
        private readonly List<Player> activePlayers = new();
        private MotionData motionData;
        private StreamingRecordingReader reader;
        private FixedFrameTime fixedFrameTime;
        private string loadedFilePath;
        private float normalizedStartTime;
        private int currentFrameIndex;
        private bool _playbackReady;
        private Coroutine _prepareCoroutine;

        public StreamingRecordingReader Reader => reader;


        private void Start() {
            UpdateActivePlayers();
        }
        
        private void Update() {
            // Update window position and evict stale frames
            if (reader != null && motionData != null) {
                reader.SetPlaybackPosition(currentFrameIndex);
                reader.DrainResults(motionData);
            }

            if(GlobalStateMachine.Instance.IsPlaying && _playbackReady) {
                // If audio is loading or seeking (e.g. commentary transition), wait for it.
                // We use the existing WaitForAudioAndResume coroutine to ensure consistent state handling.
                if (audioReplay != null && audioReplay.IsBusy) {
                    _playbackReady = false;
                    StartCoroutine(WaitForAudioAndResume());
                    return;
                }
                fixedFrameTime.Update();
            }
        }

        private void OnDestroy() {
            reader?.Dispose();
        }
        
        public void SetReplayConfiguration(ReplayConfiguration newConfig) {
            ReplayConfiguration = newConfig;
            UpdateActivePlayers();
        }

        public void SetMotionData(MotionData data, string filePath, StreamingRecordingReader newReader = null) {
            // When a new reader is provided, dispose the old one and switch.
            // When data is null (unloading clip), dispose the reader.
            // When no reader is provided but data is non-null (e.g. insertion sub-clip), keep the existing reader.
            if(newReader != null && newReader != reader) {
                reader?.Dispose();
                reader = newReader;
            } else if(data == null && reader != null) {
                reader.Dispose();
                reader = null;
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

            audioReplay.SetReader(reader);

            foreach(var player in activePlayers) {
                player.Init(data);
            }
        }

        public void RefreshMetadata() {
            if (reader != null && motionData != null) {
                reader.Refresh(motionData);
                ClipLengthInSeconds = MotionDataUtils.GetEffectiveClipLength(motionData);
            }
        }


        public void Play() {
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
            // Wait for audio chunks to load before starting players
            if (ReplayConfiguration.replayAudio && audioReplay != null) {
                yield return audioReplay.PreloadAndWait(motionData);
            }

            foreach(var player in activePlayers) {
                player.StartReplay(motionData);
            }

            // Don't advance frames until audio is actually ready to play.
            // This prevents desync between frames and audio.
            if (ReplayConfiguration.replayAudio && audioReplay != null) {
                yield return audioReplay.WaitUntilReady();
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
            // Buffer underrun: frame not yet loaded from background thread
            if (!motionData.frames.IsLoaded(currentFrameIndex) && currentFrameIndex < motionData.totalFrameCount) {
                return; // Skip this tick, will retry on next FixedFrameTime callback
            }

            var isWithinOriginalFrames = currentFrameIndex < motionData.totalFrameCount;
            var isBeyondOriginalFrames = !isWithinOriginalFrames;
            var isBeyondEffectiveClipLength = ReplayTimeInSeconds >= ClipLengthInSeconds;
            
            if(isBeyondOriginalFrames) {
                if(IsLooping) {
                    JumpToTime(0);
                }
                else if(GlobalStateMachine.Instance.State == GlobalState.RecordingCommentary) {
                    // Stay at the last frame while the commentary recording continues.
                    // Don't advance the frame index or call FinishedPlaying.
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
                    
                    var tempCopyOfActivePlayers = new List<Player>(activePlayers);
                    foreach(var player in tempCopyOfActivePlayers) {
                        player.EvaluateNextKeyframe(motionData, lastFrameIndex);
                    }
                    foreach(var player in activePlayers) {
                        player.PlayNextKeyframe(motionData, lastFrameIndex);
                    }
                    return;
                }
            }
            
            var tempCopyOfActivePlayersNormal = new List<Player>(activePlayers);
            foreach(var player in tempCopyOfActivePlayersNormal) {
                // Players may change the replay manager's configuration in this step.
                player.EvaluateNextKeyframe(motionData, currentFrameIndex);
            }
            
            foreach(var player in activePlayers) {
                player.PlayNextKeyframe(motionData, currentFrameIndex);
            }

            ReplayTimeInSeconds = MotionDataUtils.GetTimestampForIndex(motionData, currentFrameIndex);
            NormalizedReplayTime = ReplayTimeInSeconds / ClipLengthInSeconds;
            currentFrameIndex++;
        }

        public void JumpToTime(float normalizedTargetTime) {
            if(motionData == null) return;
            var frameIndexBeforeJumping = currentFrameIndex;

            var targetTime = normalizedTargetTime * ClipLengthInSeconds;
            currentFrameIndex = motionData.frames.FindFrameForTimestamp(targetTime);

            // Signal the reader to load frames around the seek target (no blocking)
            if (reader != null)
                reader.SetPlaybackPosition(currentFrameIndex);

            if(currentFrameIndex == frameIndexBeforeJumping) {
                // nothing to do.
                return;
            }

            ReplayTimeInSeconds = motionData.frames.GetTimestamp(currentFrameIndex);
            NormalizedReplayTime = ReplayTimeInSeconds / ClipLengthInSeconds;
            
            var tempCopyOfActivePlayers = new List<Player>(activePlayers);
            foreach(var player in tempCopyOfActivePlayers) {
                // Players may change the replay manager's configuration in this step.
                player.EvaluateKeyframeAtIndex(motionData, currentFrameIndex);
            }
            
            foreach(var player in activePlayers) {
                player.JumpToKeyframeAtIndex(motionData, currentFrameIndex, frameIndexBeforeJumping);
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

            // Freeze frames while audio seeks, then resume.
            // Skip if playback is ending (end-of-clip already stopped all players).
            if (_playbackReady && ReplayConfiguration.replayAudio && audioReplay != null
                && !(jumpedToLastTimestampInClip && !IsLooping)) {
                _playbackReady = false;
                StartCoroutine(WaitForAudioAndResume());
            }
        }

        private IEnumerator WaitForAudioAndResume() {
            yield return audioReplay.WaitUntilReady();
            _playbackReady = true;
        }
        
        public float GetCurrentTimestamp() {
            if (motionData.frames.Count == 0) return 0;
            var clampedFrameIndex = Mathf.Clamp(currentFrameIndex - 1, 0, motionData.totalFrameCount - 1);
            return motionData.frames.GetTimestamp(clampedFrameIndex);
        }

        private void UpdateActivePlayers() {
            activePlayers.Clear();
            if(ReplayConfiguration.replayAudio) activePlayers.Add(audioReplay);
            if(ReplayConfiguration.replayObjects) activePlayers.Add(objectReplay);
            if(ReplayConfiguration.replayEvents) activePlayers.Add(eventReplay);
            if(ReplayConfiguration.replayGestures) activePlayers.Add(gestureReplay);
            if(ReplayConfiguration.replayCommentary) activePlayers.Add(commentaryReplay);
            if(ReplayConfiguration.replayInsertionGestures) activePlayers.Add(insertionGestureReplay);
        }
        
        private void ResetReplayTime() {
            currentFrameIndex = 0;
            ReplayTimeInSeconds = 0;
            NormalizedReplayTime = 0;
            _playbackReady = false;
        }
    }
}