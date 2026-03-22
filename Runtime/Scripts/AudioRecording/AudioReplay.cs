using UnityEngine;
using VRRecorder.Core;
using System;
using System.Collections;
using VRRecorder.Binary;
using VRRecorder.Utils;
using Frame = VRRecorder.Core.Frame;
using Metadata = VRRecorder.Core.Metadata;

namespace VRRecorder.AudioRecording {
    public class AudioReplay : Player {
        [SerializeField] private AudioSource audioSource;

        private StreamingAudioPlayback playback;
        private ReplayManager replayManager;
        private Coroutine seekCoroutine;
        private Core.AudioRecording pendingAudioStart;

        public override bool IsReady => playback == null || playback.IsReady;
        public int UnderrunCount => playback?.UnderrunCount ?? 0;
        internal AudioSource AudioSourceRef => audioSource;
        internal StreamingAudioPlayback Playback => playback;

        private void Awake() {
            if(audioSource == null) {
                audioSource = GetComponent<AudioSource>();
            }

            replayManager = FindObjectOfType<ReplayManager>();
            playback = new StreamingAudioPlayback(audioSource);
        }

        public override void StartReplay(Metadata metadata) {
            if(playback.IsSetUp) {
                playback.Stop();
            }

            var replayTime = replayManager != null ? replayManager.ReplayTimeInSeconds : 0f;
            if(metadata?.audioRecordings == null || metadata.audioRecordings.Count == 0) {
                return;
            }

            Core.AudioRecording target = null;
            foreach(var r in metadata.audioRecordings) {
                if(replayTime >= r.timestamp && replayTime < r.timestamp + r.durationInSeconds) {
                    target = r;
                    break;
                }
            }

            if(target != null) {
                PlayAudioRecording(target.streamId, target.durationInSeconds, replayTime - target.timestamp, target.sampleRate);
            }
            else if(metadata.audioRecordings.Count > 0 && replayTime < metadata.audioRecordings[0].timestamp + metadata.audioRecordings[0].durationInSeconds) {
                // Audio recording hasn't started yet at this replay time. Defer setup until
                // replay time reaches the audio's timestamp so the clip is correctly aligned.
                pendingAudioStart = metadata.audioRecordings[0];
            }
        }

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            if(pendingAudioStart == null) return;
            var replayTime = replayManager != null ? replayManager.ReplayTimeInSeconds : 0f;
            if(replayTime < pendingAudioStart.timestamp) return;

            var target = pendingAudioStart;
            pendingAudioStart = null;
            var seekTime = replayTime - target.timestamp;
            PlayAudioRecording(target.streamId, target.durationInSeconds, seekTime, target.sampleRate);
            if(GlobalStateMachine.Instance.IsPlaying) {
                StopSeekCoroutine();
                seekCoroutine = StartCoroutine(WaitAndBeginPlayback());
            }
        }

        public override void BeginPlayback() {
            playback?.BeginPlayback();
        }

        public override void Pause() {
            playback?.Pause();
        }

        public void SetMuted(bool muted) {
            if(audioSource != null) {
                audioSource.mute = muted;
            }
        }

        public override void StopReplay() {
            StopSeekCoroutine();
            playback?.Stop();
            pendingAudioStart = null;
        }

        public void PlayAudioRecording(string streamId, float durationInSeconds, float seekTime, int sampleRate) {
            if(string.IsNullOrEmpty(streamId)) {
                return;
            }

            var reader = replayManager?.Reader;
            playback.Setup(reader, streamId, durationInSeconds, seekTime, sampleRate,
                info => info.audioStreamId == streamId);
        }

        public void JumpToTime(float timeInSeconds, Metadata metadata, bool play) {
            if(metadata?.audioRecordings == null || metadata.audioRecordings.Count == 0) {
                StopReplay();
                return;
            }

            Core.AudioRecording targetRecording = null;
            foreach(var audio in metadata.audioRecordings) {
                var audioEnd = audio.timestamp + audio.durationInSeconds;
                if(timeInSeconds >= audio.timestamp && timeInSeconds < audioEnd) {
                    targetRecording = audio;
                    break;
                }
            }

            if(targetRecording == null) {
                // Check if we're before the first recording's start
                if(metadata.audioRecordings.Count > 0) {
                    var first = metadata.audioRecordings[0];
                    if(timeInSeconds < first.timestamp + first.durationInSeconds) {
                        StopReplay();
                        pendingAudioStart = first;
                        return;
                    }
                }
                StopReplay();
                return;
            }

            var seekIntoRecording = timeInSeconds - targetRecording.timestamp;
            PlayAudioRecording(targetRecording.streamId, targetRecording.durationInSeconds, seekIntoRecording, targetRecording.sampleRate);
            if(play) {
                StopSeekCoroutine();
                seekCoroutine = StartCoroutine(WaitAndBeginPlayback());
            }
        }

        private IEnumerator WaitAndBeginPlayback() {
            var timeout = 2f;
            while(!playback.IsReady && timeout > 0) {
                timeout -= Time.deltaTime;
                yield return null;
            }

            playback.BeginPlayback();
            seekCoroutine = null;
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeSeek, Func<int, Frame?> getFrame) {
            if(!playback.IsSetUp && pendingAudioStart == null) return;
            pendingAudioStart = null;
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

        private void OnDestroy() {
            StopReplay();
        }
    }
}
