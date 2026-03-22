using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VRRecorder.VoiceoverMode;
using Unity.Profiling;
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
        internal static readonly ProfilerMarker ReplayFrameMarker = new("VRRec.ReplayFrame");

        [SerializeField] private GestureReplay gestureReplay;
        [SerializeField] private GestureReplay branchingRecordingGestureReplay;
        [SerializeField] private ObjectReplay objectReplay;
        [SerializeField] private EventReplay eventReplay;
        [SerializeField] private VoiceoverReplay voiceoverReplay;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private RecordingIndicatorUI recordingIndicatorUI;
        private const float chunkLoadTimeoutInSec = 30f;

        [HideInInspector] public UnityEvent onReplayStart = new();
        [HideInInspector] public UnityEvent onReplayPaused = new();
        [HideInInspector] public UnityEvent onReplayFinished = new();
        [HideInInspector] public UnityEvent onJumpToTime = new();
        [HideInInspector] public UnityEvent onMetadataChanged = new();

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

        private float lastLogTime;

        private void Update() {
            var isPlaying = GlobalStateMachine.Instance.IsPlaying;

            if(isPlaying && IsPlaybackReady) {
                fixedFrameTime.Update();
            }

            // Periodic log while state is Playing but frames might not be advancing.
            if(isPlaying && Time.time - lastLogTime > 1f) {
                lastLogTime = Time.time;
                Debug.Log($"[ReplayManager] state={GlobalStateMachine.Instance.State} ready={IsPlaybackReady} " +
                          $"frame={clock.CurrentFrameIndex}/{metadata?.totalFrameCount} " +
                          $"time={clock.ReplayTimeInSeconds:F4}/{clock.ClipLengthInSeconds:F4} " +
                          $"norm={clock.NormalizedReplayTime:F4} finished={clock.IsFinished} " +
                          $"prepareCoroutine={prepareCoroutine != null}");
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

        public void LoadRecording(Metadata data, string filePath, StreamingRecordingReader newReader = null) {
            if(Reader != null && Reader != newReader) {
                Reader.Dispose();
            }

            Reader = newReader;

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
            onMetadataChanged.Invoke();
        }

        public async Task RefreshMetadata() {
            if(Reader == null || metadata == null) return;

            IsPlaybackReady = false;
            await Reader.RefreshMetadata();

            metadata = Reader.Metadata;
            clock.SetMetadata(metadata);
            ForEachPlayer(p => p.Init(metadata));
            IsPlaybackReady = true;
            onMetadataChanged.Invoke();
        }

        public void Play(float? overrideTargetTime = null) {
            if(metadata == null) return;
            Debug.Log($"[ReplayManager] Play called. overrideTarget={overrideTargetTime} state={GlobalStateMachine.Instance.State} clockFinished={clock.IsFinished}");
            IsPlaybackReady = false;
            if(clock.IsFinished) JumpToTime(0);

            var targetNormalizedReplayTime = overrideTargetTime ?? clock.NormalizedReplayTime;

            var savegameManager = SceneReferencesManager.Instance.savegameManager;
            savegameManager.LoadSave(metadata.savegameId, () => {
                JumpToTime(targetNormalizedReplayTime);
                onReplayStart.Invoke();
                StartPrepareCoroutine(PrepareAndStartPlayback());
            });
        }

        public void Pause() {
            onReplayPaused.Invoke();
            ForEachPlayer(player => player.Pause());
        }

        public void JumpToTime(float normalizedTargetTime) {
            var seekResult = clock.Seek(normalizedTargetTime);
            if(!seekResult.changed) return;

            var targetFrameIndex = clock.CurrentFrameIndex - 1;
            Reader?.SetPlaybackPosition(targetFrameIndex);

            // Pause playback until surrounding chunks are loaded.
            if(Reader != null && !Reader.IsReadyForPlayback(targetFrameIndex, clock.ReplayTimeInSeconds)) {
                StartPrepareCoroutine(WaitForSeekReady());
            }

            Func<int, Frame?> getFrame = Reader != null ? idx => Reader.GetFrame(idx) : _ => null;
            ForEachPlayer(player => player.JumpToKeyframeAtIndex(targetFrameIndex, seekResult.frameIndexBeforeSeek, getFrame));

            onJumpToTime?.Invoke();

            if(seekResult.seekedToEnd && !clock.IsLooping) {
                StopPlayers(notifyFinished: true);
            }
        }

        private void PlayNextFrame() {
            using var _ = ReplayFrameMarker.Auto();
            var result = clock.AdvanceFrame();

            if(result is FrameAdvanceResult.Normal or FrameAdvanceResult.HoldLastFrame) {
                Reader?.SetPlaybackPosition(clock.CurrentFrameIndex - 1);
            }

            if(result != FrameAdvanceResult.Normal) {
                Debug.Log($"[ReplayManager] AdvanceFrame={result} frame={clock.CurrentFrameIndex}/{metadata?.totalFrameCount} " +
                          $"time={clock.ReplayTimeInSeconds:F4}/{clock.ClipLengthInSeconds:F4} state={GlobalStateMachine.Instance.State}");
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
                    if(GlobalStateMachine.Instance.State is not GlobalState.RecordingVoiceover) {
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
            ForEachPlayer(player => player.PlayNextKeyframe(batch, localIndex));
        }

        private void FinishPlayback() {
            Debug.Log($"[ReplayManager] FinishPlayback called. state={GlobalStateMachine.Instance.State}");
            StopPlayers(notifyFinished: true);
            GlobalStateMachine.Instance.FinishedPlaying();
            Debug.Log($"[ReplayManager] FinishPlayback done. state={GlobalStateMachine.Instance.State}");
        }

        internal void StopPlayers(bool notifyFinished = false) {
            if(notifyFinished) {
                onReplayFinished?.Invoke();
            }
            ForEachPlayer(player => player.StopReplay());
        }

        private IEnumerator PrepareAndStartPlayback() {
            if(Reader != null) {
                var timeout = chunkLoadTimeoutInSec;
                while(!Reader.IsReadyForPlayback(clock.CurrentFrameIndex, clock.ReplayTimeInSeconds)) {
                    timeout -= Time.deltaTime;
                    if(timeout <= 0) {
                        Debug.LogError("[ReplayManager] Timed out waiting for chunks to load. Stopping playback.");
                        GlobalStateMachine.Instance.Notify("Failed to load recording data.");
                        FinishPlayback();
                        prepareCoroutine = null;
                        yield break;
                    }
                    yield return null;
                }
            }

            ForEachPlayer(player => player.StartReplay(metadata));

            var syncTimeout = 2f;
            while(syncTimeout > 0 && !activePlayers.All(p => p.IsReady)) {
                syncTimeout -= Time.deltaTime;
                yield return null;
            }

            if(syncTimeout <= 0) {
                var notReady = string.Join(", ", activePlayers.Where(p => !p.IsReady).Select(p => p.GetType().Name));
                Debug.LogWarning($"[ReplayManager] PrepareAndStartPlayback sync timed out. Not ready: {notReady}");
            }

            ForEachPlayer(player => player.BeginPlayback());
            IsPlaybackReady = true;
            Debug.Log($"[ReplayManager] PrepareAndStartPlayback complete. IsPlaybackReady=true frame={clock.CurrentFrameIndex} time={clock.ReplayTimeInSeconds:F4}");
            prepareCoroutine = null;
        }

        private IEnumerator WaitForSeekReady() {
            var timeout = chunkLoadTimeoutInSec;
            while(Reader != null && !Reader.IsReadyForPlayback(clock.CurrentFrameIndex - 1, clock.ReplayTimeInSeconds)) {
                timeout -= Time.deltaTime;
                if(timeout <= 0) {
                    Debug.LogError("[ReplayManager] Timed out waiting for chunks after seek. Stopping playback.");
                    GlobalStateMachine.Instance.Notify("Failed to load recording data.");
                    FinishPlayback();
                    prepareCoroutine = null;
                    yield break;
                }
                yield return null;
            }

            IsPlaybackReady = true;
            prepareCoroutine = null;
        }

        private void StartPrepareCoroutine(IEnumerator routine) {
            if(prepareCoroutine != null) {
                Debug.Log("[ReplayManager] Cancelling existing prepare coroutine.");
                StopCoroutine(prepareCoroutine);
            }
            IsPlaybackReady = false;
            prepareCoroutine = StartCoroutine(routine);
        }

        private void ForEachPlayer(Action<Player> action) {
            foreach(var player in activePlayers) {
                action(player);
            }
        }

        private void UpdateActivePlayers() {
            activePlayers.Clear();
            if(ReplayConfiguration.replayObjects) activePlayers.Add(objectReplay);
            if(ReplayConfiguration.replayEvents) activePlayers.Add(eventReplay);
            if(ReplayConfiguration.replayGestures) activePlayers.Add(gestureReplay);
            if(ReplayConfiguration.replayVoiceover) activePlayers.Add(voiceoverReplay);
            if(ReplayConfiguration.replayBranchingRecordingGestures) activePlayers.Add(branchingRecordingGestureReplay);
            if(ReplayConfiguration.replayAudio) activePlayers.Add(audioReplay);
        }
    }
}
