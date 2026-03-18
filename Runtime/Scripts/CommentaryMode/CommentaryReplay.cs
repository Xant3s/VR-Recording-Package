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

namespace CommentaryMode {
    public class CommentaryReplay : Player {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private GestureReplay gestureReplay;

        private Annotation loadedCommentary;
        private StreamingAudioPlayback commentaryPlayback;
        private Coroutine playCoroutine;

        public override bool IsReady => commentaryPlayback == null || commentaryPlayback.IsReady;
        public int UnderrunCount => commentaryPlayback?.UnderrunCount ?? 0;

        private void Awake() {
            var commentaryAudioSource = gameObject.AddComponent<AudioSource>();
            commentaryAudioSource.playOnAwake = false;
            commentaryAudioSource.loop = false;
            commentaryPlayback = new StreamingAudioPlayback(commentaryAudioSource);
        }

        public override void StopReplay() {
            StopCommentaryAudio();
            audioReplay.SetMuted(false);
            gestureReplay.StopReplay();
        }

        public override void Pause() {
            commentaryPlayback?.Pause();
            gestureReplay.Pause();
        }

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            UpdateCommentaryState(replayManager.ReplayTimeInSeconds);

            if(loadedCommentary != null) {
                PlayGestureFrame();
            }
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeSeek, Func<int, Frame?> getFrame) {
            var targetTimestamp = MetadataUtils.GetTimestampForIndex(replayManager.GetMetadata(), targetFrameIndex);
            UpdateCommentaryState(targetTimestamp);

            if(loadedCommentary == null) return;

            var audioClipStartTime = targetTimestamp - loadedCommentary.timestamp;
            gestureReplay.StartReplay(CreateMockMetadata(loadedCommentary));
            PlayGestureFrame();
            PlayCommentaryAudio(loadedCommentary, audioClipStartTime, GlobalStateMachine.Instance.IsPlaying);
        }

        private void UpdateCommentaryState(float timestamp) {
            var metadata = replayManager.GetMetadata();
            var commentaryToPlay = MetadataUtils.TryGetCommentaryForTimestamp(metadata, timestamp);

            if(loadedCommentary != null && !IsSameCommentary(commentaryToPlay, loadedCommentary)) {
                StopReplay();
                loadedCommentary = null;
                commentaryToPlay = MetadataUtils.TryGetCommentaryForTimestamp(metadata, timestamp);
            }

            if(commentaryToPlay != null && !IsSameCommentary(commentaryToPlay, loadedCommentary)) {
                loadedCommentary = commentaryToPlay;
                audioReplay.SetMuted(true);
                gestureReplay.StartReplay(CreateMockMetadata(commentaryToPlay));
                PlayCommentaryAudio(commentaryToPlay, 0, GlobalStateMachine.Instance.IsPlaying);
            }
        }

        private static bool IsSameCommentary(Annotation a, Annotation b) {
            return a != null && b != null && a.streamId == b.streamId;
        }

        private Metadata CreateMockMetadata(Annotation commentary) {
            var fps = replayManager.GetMetadata()?.framesPerSecond ?? RecordingConfiguration.framesPerSecond;
            return new Metadata {
                firstFrameTimestamp = commentary.timestamp,
                clipLengthInSeconds = commentary.durationInSeconds,
                framesPerSecond = fps,
                totalFrameCount = Mathf.FloorToInt(commentary.durationInSeconds * fps)
            };
        }

        private void PlayGestureFrame() {
            var currentTimestamp = replayManager.ReplayTimeInSeconds;
            var timeIntoCommentary = currentTimestamp - loadedCommentary.timestamp;
            var fps = replayManager.GetMetadata()?.framesPerSecond ?? RecordingConfiguration.framesPerSecond;
            var frameIndexInCommentary = Mathf.FloorToInt(timeIntoCommentary * fps);

            var localIdx = -1;
            var batch = replayManager.Reader?.GetBatchForFrame(frameIndexInCommentary, loadedCommentary.streamId, out localIdx);

            if(batch != null) {
                gestureReplay.PlayNextKeyframe(batch, localIdx);
            }
        }

        #region Commentary Audio Playback

        private void PlayCommentaryAudio(Annotation commentary, float seekTime, bool play) {
            if(string.IsNullOrEmpty(commentary?.streamId)) return;

            var reader = replayManager?.Reader;
            var annotationId = commentary.streamId;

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

            commentaryPlayback.Setup(reader, headerKey, commentary.durationInSeconds, seekTime, commentary.sampleRate, info 
                => info.annotationName == annotationId && info.type == ChunkType.Audio);

            if(play) {
                StopPlayCoroutine();
                playCoroutine = StartCoroutine(WaitAndPlayCommentary());
            }
        }

        private IEnumerator WaitAndPlayCommentary() {
            var timeout = 2f;
            while(commentaryPlayback != null && !commentaryPlayback.IsReady && timeout > 0) {
                timeout -= Time.deltaTime;
                yield return null;
            }

            while(replayManager != null && !replayManager.IsPlaybackReady) {
                yield return null;
            }

            commentaryPlayback?.BeginPlayback();
            playCoroutine = null;
        }

        private void StopCommentaryAudio() {
            StopPlayCoroutine();
            commentaryPlayback?.Stop();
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
