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

        [HideInInspector] public UnityEvent onReplayStart = new();
        [HideInInspector] public UnityEvent onReplayPaused = new();
        [HideInInspector] public UnityEvent onReplayFinished = new();
        [HideInInspector] public UnityEvent onJumpToTime = new();

        public float NormalizedReplayTime => clock.NormalizedReplayTime;
        public float ReplayTimeInSeconds => clock.ReplayTimeInSeconds;
        public float ClipLengthInSeconds => clock.ClipLengthInSeconds;

        public StreamingRecordingReader Reader { get; private set; }
        public bool IsPlaybackReady { get; private set; }
        private ReplayConfiguration ReplayConfiguration { get; set; } = ReplayConfiguration.DefaultConfiguration();

        private readonly PlaybackClock clock = new();
        private readonly List<Player> activePlayers = new();
        private Metadata metadata;
        private FixedFrameTime fixedFrameTime;
        private string loadedFilePath;
        private Coroutine prepareCoroutine;

        
        private void Start() {
            UpdateActivePlayers();
        }

        private void Update() {
            if(GlobalStateMachine.Instance.IsPlaying && IsPlaybackReady) {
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

        public void SetMetadata(Metadata data, string filePath, StreamingRecordingReader newReader = null) {
            if(newReader != null && Reader != null && Reader != newReader) {
                Reader.Dispose();
            }

            if(newReader != null) {
                Reader = newReader;
            }

            metadata = data;
            loadedFilePath = filePath;
            clock.SetMetadata(data);
            eventReplay.SetReader(Reader);
            IsPlaybackReady = false;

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

        public void RefreshMetadata() {
            if(Reader == null || metadata == null) return;

            Reader.RefreshMetadata();
            clock.SetMetadata(metadata);

            foreach(var player in activePlayers) {
                player.Init(metadata);
            }
        }

        public void Play() {
            if(metadata == null) return;
            if(clock.IsClipFinished()) JumpToTime(0);

            var targetNormalizedReplayTime = clock.NormalizedReplayTime;

            savegameManager.LoadSave(metadata.savegameId, () => {
                clock.Reset();
                JumpToTime(targetNormalizedReplayTime);
                onReplayStart.Invoke();

                if(prepareCoroutine != null) StopCoroutine(prepareCoroutine);
                IsPlaybackReady = false;
                prepareCoroutine = StartCoroutine(PrepareAndStartPlayback());
            });
        }

        private IEnumerator PrepareAndStartPlayback() {
            if(Reader != null) {
                while(!Reader.IsReadyForPlayback(clock.CurrentFrameIndex, clock.ReplayTimeInSeconds)) {
                    yield return null;
                }
            }

            foreach(var player in activePlayers) {
                player.StartReplay(metadata);
            }

            var syncTimeout = 2f;
            while(syncTimeout > 0) {
                var allReady = true;
                foreach(var player in activePlayers) {
                    if(!player.IsReady) {
                        allReady = false;
                        break;
                    }
                }

                if(allReady) break;
                syncTimeout -= Time.deltaTime;
                yield return null;
            }

            foreach(var player in activePlayers) {
                player.BeginPlayback();
            }

            IsPlaybackReady = true;
            prepareCoroutine = null;
        }

        public void Pause() {
            onReplayPaused.Invoke();

            foreach(var player in activePlayers) {
                player.Pause();
            }
        }

        public Metadata GetMetadata() => metadata;

        public string GetLoadedFilePath() => loadedFilePath;

        public void ToggleIsLooping() => clock.ToggleIsLooping();

        private void PlayNextFrame() {
            var result = clock.AdvanceFrame();

            if(result is FrameAdvanceResult.Normal or FrameAdvanceResult.HoldLastFrame) {
                Reader?.SetPlaybackPosition(clock.ReplayTimeInSeconds);
            }

            switch(result) {
                case FrameAdvanceResult.Normal:
                    DispatchFrameToPlayers(clock.CurrentFrameIndex - 1);
                    break;
                case FrameAdvanceResult.HoldLastFrame:
                    DispatchFrameToPlayers(clock.LastFrameIndex);
                    break;
                case FrameAdvanceResult.Looped:
                    JumpToTime(0);
                    break;
                case FrameAdvanceResult.Finished:
                    if(GlobalStateMachine.Instance.State == GlobalState.RecordingCommentary)
                        break;
                    FinishPlayback();
                    break;
                case FrameAdvanceResult.Stalled:
                    break;
            }
        }

        public void JumpToTime(float normalizedTargetTime) {
            var seekResult = clock.Seek(normalizedTargetTime);
            if(!seekResult.changed) return;

            Reader?.SetPlaybackPosition(clock.ReplayTimeInSeconds);

            var targetFrameIndex = clock.CurrentFrameIndex - 1;

            if(Reader != null && !Reader.IsReadyForPlayback(targetFrameIndex, clock.ReplayTimeInSeconds)) {
                IsPlaybackReady = false;
                if(prepareCoroutine != null) StopCoroutine(prepareCoroutine);
                prepareCoroutine = StartCoroutine(WaitForSeekReady());
            }

            // Evaluate pass — may modify activePlayers (e.g., CommentaryReplay)
            var playersSnapshot = new List<Player>(activePlayers);
            foreach(var player in playersSnapshot) {
                player.EvaluateKeyframeAtIndex(metadata, targetFrameIndex);
            }

            // Apply pass — uses potentially updated activePlayers
            Func<int, Frame?> getFrame = Reader != null ? idx => Reader.GetFrame(idx) : _ => null;
            foreach(var player in activePlayers) {
                player.JumpToKeyframeAtIndex(targetFrameIndex, seekResult.frameIndexBeforeSeek, getFrame);
            }

            onJumpToTime?.Invoke();

            if(seekResult.seekedToEnd && !clock.IsLooping) {
                onReplayFinished?.Invoke();

                foreach(var player in activePlayers) {
                    player.StopReplay();
                }
            }
        }

        private IEnumerator WaitForSeekReady() {
            while(Reader != null && !Reader.IsReadyForPlayback(clock.CurrentFrameIndex - 1, clock.ReplayTimeInSeconds)) {
                yield return null;
            }

            IsPlaybackReady = true;
            prepareCoroutine = null;
        }

        public float GetCurrentTimestamp() {
            return clock.ReplayTimeInSeconds;
        }

        private void DispatchFrameToPlayers(int frameIndex) {
            var localIndex = -1;
            var batch = Reader?.GetBatchForFrame(frameIndex, null, out localIndex);

            // Evaluate pass — may modify activePlayers (e.g., CommentaryReplay)
            var playersSnapshot = new List<Player>(activePlayers);
            foreach(var player in playersSnapshot) {
                player.EvaluateNextKeyframe(metadata, frameIndex);
            }

            // Apply pass — uses potentially updated activePlayers
            if(batch != null) {
                foreach(var player in activePlayers) {
                    player.PlayNextKeyframe(batch, localIndex);
                }
            }
        }

        private void FinishPlayback() {
            onReplayFinished?.Invoke();

            foreach(var player in activePlayers) {
                player.StopReplay();
            }

            GlobalStateMachine.Instance.FinishedPlaying();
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
    }
}
