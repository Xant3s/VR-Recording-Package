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

        public ReplayConfiguration ReplayConfiguration { get; private set; } =
            ReplayConfiguration.DefaultConfiguration();

        public bool IsLooping {
            get => clock.IsLooping;
            protected set => clock.IsLooping = value;
        }

        public float NormalizedReplayTime => clock.NormalizedReplayTime;
        public float ReplayTimeInSeconds => clock.ReplayTimeInSeconds;
        public float ClipLengthInSeconds => clock.ClipLengthInSeconds;

        public StreamingRecordingReader Reader { get; private set; }

        private readonly PlaybackClock clock = new();
        private readonly List<Player> activePlayers = new();
        private Metadata metadata;
        private FixedFrameTime fixedFrameTime;
        private string loadedFilePath;
        public bool IsPlaybackReady => playbackReady;
        private bool playbackReady;
        private Coroutine prepareCoroutine;

        private void Start() {
            UpdateActivePlayers();
        }

        private void Update() {
            if(Reader != null && metadata != null) {
                Reader.SetPlaybackPosition(clock.ReplayTimeInSeconds);
            }

            if(GlobalStateMachine.Instance.IsPlaying && playbackReady) {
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
            clock.SetMetadata(data, Reader);
            eventReplay.SetReader(Reader);
            playbackReady = false;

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
            clock.SetMetadata(metadata, Reader);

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
                playbackReady = false;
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

            playbackReady = true;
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

            switch(result) {
                case FrameAdvanceResult.Normal:
                    DispatchFrameToPlayers(clock.CurrentFrameIndex - 1);
                    break;
                case FrameAdvanceResult.HoldLastFrame:
                    DispatchFrameToPlayers(clock.GetLastFrameIndex());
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

            var targetFrameIndex = clock.CurrentFrameIndex - 1;

            if(Reader != null && !Reader.IsReadyForPlayback(targetFrameIndex, clock.ReplayTimeInSeconds)) {
                playbackReady = false;
                if(prepareCoroutine != null) StopCoroutine(prepareCoroutine);
                prepareCoroutine = StartCoroutine(WaitForSeekReady());
            }

            var tempCopyOfActivePlayers = new List<Player>(activePlayers);
            foreach(var player in tempCopyOfActivePlayers) {
                player.EvaluateKeyframeAtIndex(metadata, targetFrameIndex);
            }

            Func<int, Frame?> getFrame = Reader != null ? idx => Reader.GetFrame(idx) : _ => null;
            foreach(var player in activePlayers) {
                player.JumpToKeyframeAtIndex(targetFrameIndex, seekResult.frameIndexBeforeJumping, getFrame);
            }

            onJumpToTime?.Invoke();

            if(seekResult.jumpedToEnd && !clock.IsLooping) {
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

            playbackReady = true;
            prepareCoroutine = null;
        }

        public float GetCurrentTimestamp() => clock.GetCurrentTimestamp();

        private void DispatchFrameToPlayers(int frameIndex) {
            var localIdx = -1;
            var batch = Reader?.GetBatchForFrame(frameIndex, null, out localIdx);

            var tempCopyOfActivePlayers = new List<Player>(activePlayers);
            foreach(var player in tempCopyOfActivePlayers) {
                player.EvaluateNextKeyframe(metadata, frameIndex);
            }

            if(batch != null) {
                foreach(var player in activePlayers) {
                    player.PlayNextKeyframe(batch, localIdx);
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
