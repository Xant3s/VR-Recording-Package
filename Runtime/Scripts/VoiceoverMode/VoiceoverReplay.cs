using System;
using System.Collections;
using UnityEngine;
using VRRecorder.AudioRecording;
using VRRecorder.Binary;
using VRRecorder.Core;
using VRRecorder.GestureRecording;
using VRRecorder.Utils;
using Annotation = VRRecorder.Core.Annotation;
using Metadata = VRRecorder.Core.Metadata;
using Frame = VRRecorder.Core.Frame;

namespace VRRecorder.VoiceoverMode {
    public class VoiceoverReplay : Player {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private GestureReplay gestureReplay;

        private Annotation loadedVoiceover;
        private StreamingAudioPlayback voiceoverPlayback;
        private AudioSource voiceoverAudioSource;
        private Coroutine playCoroutine;

        public override bool IsReady => voiceoverPlayback == null || voiceoverPlayback.IsReady;
        public int UnderrunCount => voiceoverPlayback?.UnderrunCount ?? 0;
        internal string LoadedVoiceoverStreamId => loadedVoiceover?.streamId;
        internal AudioSource AudioSourceRef => voiceoverAudioSource;
        internal StreamingAudioPlayback VoiceoverPlayback => voiceoverPlayback;

        private void Awake() {
            voiceoverAudioSource = gameObject.AddComponent<AudioSource>();
            voiceoverAudioSource.playOnAwake = false;
            voiceoverAudioSource.loop = false;
            voiceoverPlayback = new StreamingAudioPlayback(voiceoverAudioSource);
        }

        public override void StopReplay() {
            StopVoiceoverAudio();
            audioReplay.SetMuted(false);
            gestureReplay.StopReplay();
        }

        public override void Pause() {
            voiceoverPlayback?.Pause();
            gestureReplay.Pause();
        }

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            UpdateVoiceoverState(replayManager.ReplayTimeInSeconds);

            if(loadedVoiceover != null) {
                PlayGestureFrame();
            }
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeSeek, Func<int, Frame?> getFrame) {
            var targetTimestamp = MetadataUtils.GetTimestampForIndex(replayManager.GetMetadata(), targetFrameIndex);
            if(loadedVoiceover == null) return;

            var audioClipStartTime = targetTimestamp - loadedVoiceover.timestamp;
            gestureReplay.StartReplay(CreateMockMetadata(loadedVoiceover));
            PlayGestureFrame();
            PlayVoiceoverAudio(loadedVoiceover, audioClipStartTime, GlobalStateMachine.Instance.IsPlaying);
        }

        private void UpdateVoiceoverState(float timestamp) {
            var metadata = replayManager.GetMetadata();
            var voiceoverToPlay = MetadataUtils.TryGetVoiceoverForTimestamp(metadata, timestamp);

            if(loadedVoiceover != null && !IsSameVoiceover(voiceoverToPlay, loadedVoiceover)) {
                StopReplay();
                loadedVoiceover = null;
                voiceoverToPlay = MetadataUtils.TryGetVoiceoverForTimestamp(metadata, timestamp);
            }

            if(voiceoverToPlay != null && !IsSameVoiceover(voiceoverToPlay, loadedVoiceover)) {
                loadedVoiceover = voiceoverToPlay;
                audioReplay.SetMuted(true);
                gestureReplay.StartReplay(CreateMockMetadata(voiceoverToPlay));
                PlayVoiceoverAudio(voiceoverToPlay, 0, GlobalStateMachine.Instance.IsPlaying);
            }
        }

        private static bool IsSameVoiceover(Annotation a, Annotation b) {
            return a != null && b != null && a.streamId == b.streamId;
        }

        private Metadata CreateMockMetadata(Annotation voiceover) {
            var fps = replayManager.GetMetadata()?.framesPerSecond ?? RecordingConfiguration.framesPerSecond;
            return new Metadata {
                firstFrameTimestamp = voiceover.timestamp,
                clipLengthInSeconds = voiceover.durationInSeconds,
                framesPerSecond = fps,
                totalFrameCount = Mathf.FloorToInt(voiceover.durationInSeconds * fps)
            };
        }

        private void PlayGestureFrame() {
            var currentTimestamp = replayManager.ReplayTimeInSeconds;
            var timeIntoVoiceover = currentTimestamp - loadedVoiceover.timestamp;
            var fps = replayManager.GetMetadata()?.framesPerSecond ?? RecordingConfiguration.framesPerSecond;
            var frameIndexInVoiceover = Mathf.FloorToInt(timeIntoVoiceover * fps);

            var localIdx = -1;
            var batch = replayManager.Reader?.GetBatchForFrame(frameIndexInVoiceover, loadedVoiceover.streamId, out localIdx);

            if(batch != null) {
                gestureReplay.PlayNextKeyframe(batch, localIdx);
            }
        }

        #region Voiceover Audio Playback

        private void PlayVoiceoverAudio(Annotation voiceover, float seekTime, bool play) {
            if(string.IsNullOrEmpty(voiceover?.streamId)) return;

            var reader = replayManager?.Reader;
            var annotationId = voiceover.streamId;

            // Resolve the actual audio streamId from the timeline to find the header
            string headerKey = null;
            if(reader != null) {
                var chunks = reader.Timeline.Chunks;
                foreach(var c in chunks) {
                    if(c.annotationName == annotationId && c.type == ChunkType.Audio) {
                        headerKey = c.audioStreamId;
                        break;
                    }
                }
            }

            voiceoverPlayback.Setup(reader, headerKey, voiceover.durationInSeconds, seekTime, voiceover.sampleRate, info 
                => info.annotationName == annotationId && info.type == ChunkType.Audio);

            if(play) {
                StopPlayCoroutine();
                playCoroutine = StartCoroutine(WaitAndPlayVoiceover());
            }
        }

        private IEnumerator WaitAndPlayVoiceover() {
            var timeout = 2f;
            while(voiceoverPlayback != null && !voiceoverPlayback.IsReady && timeout > 0) {
                timeout -= Time.deltaTime;
                yield return null;
            }

            while(replayManager != null && !replayManager.IsPlaybackReady) {
                yield return null;
            }

            voiceoverPlayback?.BeginPlayback();
            playCoroutine = null;
        }

        private void StopVoiceoverAudio() {
            StopPlayCoroutine();
            voiceoverPlayback?.Stop();
        }

        private void StopPlayCoroutine() {
            if(playCoroutine != null) {
                StopCoroutine(playCoroutine);
                playCoroutine = null;
            }
        }

        #endregion
    }
}
