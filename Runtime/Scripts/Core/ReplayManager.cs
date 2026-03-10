using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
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
        public SavegameManagerAdapter savegameManager;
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
        private readonly List<Player> playersCopyForEvaluation = new();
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

        public Metadata GetMetadata() => metadata;
        public string GetLoadedFilePath() => loadedFilePath;
        public float GetCurrentTimestamp() => clock.ReplayTimeInSeconds;
        public void ToggleIsLooping() => clock.ToggleIsLooping();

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
            ForEachPlayer(p => p.Init(data));
        }

        public void RefreshMetadata() {
            if(Reader == null || metadata == null) return;

            Reader.RefreshMetadata();
            StartCoroutine(RefreshMetadataRoutine());
        }

        private IEnumerator RefreshMetadataRoutine() {
            IsPlaybackReady = false;
            yield return new WaitUntil(() => !Reader.IsRefreshing);

            metadata = Reader.Metadata;
            clock.SetMetadata(metadata);
            ForEachPlayer(p => p.Init(metadata));
            IsPlaybackReady = true;
        }

        public void Play() {
            if(metadata == null) return;
            if(clock.IsClipFinished()) JumpToTime(0);

            var targetNormalizedReplayTime = clock.NormalizedReplayTime;

            savegameManager.LoadSave(metadata.savegameId, () => {
                clock.Reset();
                JumpToTime(targetNormalizedReplayTime);
                onReplayStart.Invoke();
                StartPrepareCoroutine(PrepareAndStartPlayback());
            });
        }

        public void Pause() {
            onReplayPaused.Invoke();
            ForEachPlayer(p => p.Pause());
        }

        public void JumpToTime(float normalizedTargetTime) {
            var seekResult = clock.Seek(normalizedTargetTime);
            if(!seekResult.changed) return;

            Reader?.SetPlaybackPosition(clock.ReplayTimeInSeconds);

            var targetFrameIndex = clock.CurrentFrameIndex - 1;

            if(Reader != null && !Reader.IsReadyForPlayback(targetFrameIndex, clock.ReplayTimeInSeconds)) {
                StartPrepareCoroutine(WaitForSeekReady());
            }

            // Evaluate pass — use copy because CommentaryReplay may modify activePlayers
            ForEachPlayerUsingStableCopy(p => p.EvaluateKeyframeAtIndex(metadata, targetFrameIndex));

            // Apply pass — uses potentially updated activePlayers
            Func<int, Frame?> getFrame = Reader != null ? idx => Reader.GetFrame(idx) : _ => null;
            ForEachPlayer(p => p.JumpToKeyframeAtIndex(targetFrameIndex, seekResult.frameIndexBeforeSeek, getFrame));

            onJumpToTime?.Invoke();

            if(seekResult.seekedToEnd && !clock.IsLooping) {
                StopAllPlayers();
            }
        }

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
                    if(GlobalStateMachine.Instance.State is not GlobalState.RecordingCommentary) {
                        FinishPlayback();
                    }
                    break;
                case FrameAdvanceResult.Stalled:
                    break;
            }
        }

        private void DispatchFrameToPlayers(int frameIndex) {
            var localIndex = -1;
            var batch = Reader?.GetBatchForFrame(frameIndex, null, out localIndex);

            // Evaluate pass — use copy because CommentaryReplay may modify activePlayers
            CopyActivePlayersForSafeIteration();
            foreach(var player in playersCopyForEvaluation) {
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
            StopAllPlayers();
            GlobalStateMachine.Instance.FinishedPlaying();
        }

        private void StopAllPlayers() {
            onReplayFinished?.Invoke();
            ForEachPlayer(p => p.StopReplay());
        }

        private IEnumerator PrepareAndStartPlayback() {
            if(Reader != null) {
                while(!Reader.IsReadyForPlayback(clock.CurrentFrameIndex, clock.ReplayTimeInSeconds)) {
                    yield return null;
                }
            }

            ForEachPlayer(p => p.StartReplay(metadata));

            var syncTimeout = 2f;
            while(syncTimeout > 0 && !activePlayers.All(p => p.IsReady)) {
                syncTimeout -= Time.deltaTime;
                yield return null;
            }

            ForEachPlayer(p => p.BeginPlayback());
            IsPlaybackReady = true;
            prepareCoroutine = null;
        }

        private IEnumerator WaitForSeekReady() {
            while(Reader != null && !Reader.IsReadyForPlayback(clock.CurrentFrameIndex - 1, clock.ReplayTimeInSeconds)) {
                yield return null;
            }

            IsPlaybackReady = true;
            prepareCoroutine = null;
        }

        private void StartPrepareCoroutine(IEnumerator routine) {
            if(prepareCoroutine != null) StopCoroutine(prepareCoroutine);
            IsPlaybackReady = false;
            prepareCoroutine = StartCoroutine(routine);
        }

        private void ForEachPlayer(Action<Player> action) {
            foreach(var player in activePlayers) {
                action(player);
            }
        }

        private void ForEachPlayerUsingStableCopy(Action<Player> action) {
            CopyActivePlayersForSafeIteration();
            foreach(var player in playersCopyForEvaluation) {
                action(player);
            }
        }

        private void CopyActivePlayersForSafeIteration() {
            playersCopyForEvaluation.Clear();
            playersCopyForEvaluation.AddRange(activePlayers);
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
