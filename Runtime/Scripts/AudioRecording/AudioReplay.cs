using UnityEngine;
using VRRecorder.Core;
using System;
using System.Collections;
using System.Collections.Generic;
using VRRecorder.Binary;
using VRRecorder.Utils;
using Frame = VRRecorder.Core.Frame;
using Metadata = VRRecorder.Core.Metadata;

namespace VRRecorder.AudioRecording {
    public class AudioReplay : Player {
        [SerializeField] private AudioSource audioSource;

        private ReplayManager replayManager;
        private Coroutine seekCoroutine;
        private readonly AudioPlaybackScheduler scheduler = new();
        private List<AudioPlaybackScheduler.AudioRecordingInfo> recordingInfos;

        public override bool IsReady => Playback == null || Playback.IsReady;
        public int UnderrunCount => Playback?.UnderrunCount ?? 0;
        internal AudioSource AudioSourceRef => audioSource;
        internal StreamingAudioPlayback Playback { get; private set; }

        private void Awake() {
            if(audioSource == null) {
                audioSource = GetComponent<AudioSource>();
            }

            replayManager = FindObjectOfType<ReplayManager>();
            Playback = new StreamingAudioPlayback(audioSource);
        }

        public override void Init(Metadata metadata) {
            recordingInfos = BuildRecordingInfos(metadata);
        }

        public override void StartReplay(Metadata metadata) {
            if(Playback.IsSetUp) {
                Playback.Stop();
            }

            recordingInfos = BuildRecordingInfos(metadata);
            var replayTime = replayManager != null ? replayManager.ReplayTimeInSeconds : 0f;
            var decision = scheduler.EvaluateStartReplay(replayTime, recordingInfos);
            ApplyDecision(decision, play: false);
        }

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            var replayTime = replayManager != null ? replayManager.ReplayTimeInSeconds : 0f;
            var decision = scheduler.EvaluateFrame(replayTime);
            ApplyDecision(decision, play: GlobalStateMachine.Instance.IsPlaying);
        }

        public override void BeginPlayback() {
            Playback?.BeginPlayback();
        }

        public override void Pause() {
            Playback?.Pause();
        }

        public void SetMuted(bool muted) {
            if(audioSource != null) {
                audioSource.mute = muted;
            }
        }

        public override void StopReplay() {
            StopSeekCoroutine();
            Playback?.Stop();
            scheduler.Reset();
            recordingInfos = null;
        }

        public void PlayAudioRecording(string streamId, float durationInSeconds, float seekTime, int sampleRate) {
            if(string.IsNullOrEmpty(streamId)) {
                return;
            }

            var reader = replayManager?.Reader;
            Playback.Setup(reader, streamId, durationInSeconds, seekTime, sampleRate,
                info => info.audioStreamId == streamId);
        }

        public void JumpToTime(float timeInSeconds, Metadata metadata, bool play) {
            recordingInfos ??= BuildRecordingInfos(metadata);
            var decision = scheduler.EvaluateJump(timeInSeconds, recordingInfos);
            ApplyDecision(decision, play);
        }

        private IEnumerator WaitAndBeginPlayback() {
            var timeout = 2f;
            while(!Playback.IsReady && timeout > 0) {
                timeout -= Time.deltaTime;
                yield return null;
            }

            Playback.BeginPlayback();
            seekCoroutine = null;
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeSeek, Func<int, Frame?> getFrame) {
            if(!Playback.IsSetUp && !scheduler.HasPendingStart) return;
            var metadata = replayManager?.GetMetadata();
            if(metadata == null) return;
            var targetTime = MetadataUtils.GetTimestampForIndex(metadata, targetFrameIndex);
            JumpToTime(targetTime, metadata, GlobalStateMachine.Instance.IsPlaying);
        }

        private void StopSeekCoroutine() {
            if(seekCoroutine != null) {
                StopCoroutine(seekCoroutine);
                seekCoroutine = null;
            }
        }

        private void ApplyDecision(AudioPlaybackScheduler.Decision decision, bool play) {
            switch(decision.action) {
                case AudioPlaybackScheduler.ActionType.Play:
                    PlayAudioRecording(decision.streamId, decision.duration, decision.seekTime, decision.sampleRate);
                    if(play) {
                        StopSeekCoroutine();
                        seekCoroutine = StartCoroutine(WaitAndBeginPlayback());
                    }
                    break;
                case AudioPlaybackScheduler.ActionType.Stop:
                    StopReplay();
                    break;
                case AudioPlaybackScheduler.ActionType.Defer:
                case AudioPlaybackScheduler.ActionType.None:
                    break;
            }
        }

        private static List<AudioPlaybackScheduler.AudioRecordingInfo> BuildRecordingInfos(Metadata metadata) {
            if(metadata?.audioRecordings == null || metadata.audioRecordings.Count == 0) return null;

            var infos = new List<AudioPlaybackScheduler.AudioRecordingInfo>(metadata.audioRecordings.Count);
            foreach(var r in metadata.audioRecordings) {
                infos.Add(new AudioPlaybackScheduler.AudioRecordingInfo {
                    streamId = r.streamId,
                    timestamp = r.timestamp,
                    durationInSeconds = r.durationInSeconds,
                    sampleRate = r.sampleRate
                });
            }
            return infos;
        }

        private void OnDestroy() {
            StopReplay();
        }
    }
}
