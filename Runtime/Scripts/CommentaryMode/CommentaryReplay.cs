using System;
using System.Collections;
using Core;
using UnityEngine;
using VRRecorder.AudioRecording;
using VRRecorder.Binary;
using VRRecorder.Core;
using VRRecorder.GestureRecording;
using VRRecorder.Utils;
using Metadata = VRRecorder.Core.Metadata;

namespace CommentaryMode {
    public class CommentaryReplay : Player {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private GestureReplay gestureReplay;

        private VRRecorder.Core.Annotation loadedCommentary;
        private StreamingAudioPlayback commentaryPlayback;
        private Coroutine playCoroutine;

        public override bool IsReady => commentaryPlayback == null || commentaryPlayback.IsReady;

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

        public override void EvaluateNextKeyframe(Metadata metadata, int currentFrameIndex) {
            var currentTimestamp = replayManager.ReplayTimeInSeconds;
            var commentaryToPlay = MetadataUtils.TryGetCommentaryForTimestamp(metadata, currentTimestamp);

            if(loadedCommentary != null &&
               (commentaryToPlay == null || commentaryToPlay.fileName != loadedCommentary.fileName)) {
                ResetPlayState(metadata, currentTimestamp);
                commentaryToPlay = MetadataUtils.TryGetCommentaryForTimestamp(metadata, currentTimestamp);
            }

            if(commentaryToPlay != null &&
               (loadedCommentary == null || commentaryToPlay.fileName != loadedCommentary.fileName)) {
                LoadCommentary(commentaryToPlay);
                gestureReplay.StartReplay(CreateMockMetadata(commentaryToPlay));
                StartCommentaryAudio(commentaryToPlay, 0, GlobalStateMachine.Instance.IsPlaying);
            }
        }

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            if(loadedCommentary != null) {
                PlayGestureFrame();
            }
        }

        public override void EvaluateKeyframeAtIndex(Metadata metadata, int frameIndex) {
            var targetTimestamp = MetadataUtils.GetTimestampForIndex(metadata, frameIndex);
            var commentaryToPlay = MetadataUtils.TryGetCommentaryForTimestamp(metadata, targetTimestamp);
            var isTargetFrameOutsideOfCommentary =
                !MetadataUtils.TimestampWithinAnyCommentary(metadata, targetTimestamp) && loadedCommentary != null;
            var isTargetFrameInAnotherCommentary =
                (commentaryToPlay == null ||
                 (loadedCommentary != null && commentaryToPlay.fileName != loadedCommentary.fileName)) &&
                loadedCommentary != null;

            if(isTargetFrameOutsideOfCommentary || isTargetFrameInAnotherCommentary) {
                ResetPlayState(metadata, targetTimestamp);
            }

            if(commentaryToPlay != null &&
               (loadedCommentary == null || commentaryToPlay.fileName != loadedCommentary.fileName)) {
                LoadCommentary(commentaryToPlay);
                gestureReplay.StartReplay(CreateMockMetadata(commentaryToPlay));
                StartCommentaryAudio(commentaryToPlay, 0, GlobalStateMachine.Instance.IsPlaying);
            }
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeSeek,
            Func<int, VRRecorder.Core.Frame?> getFrame) {
            if(loadedCommentary == null) return;

            var metadata = replayManager.GetMetadata();
            var targetTimestamp = MetadataUtils.GetTimestampForIndex(metadata, targetFrameIndex);
            var audioClipStartTime = targetTimestamp - loadedCommentary.timestamp;

            gestureReplay.StartReplay(CreateMockMetadata(loadedCommentary));
            PlayGestureFrame();
            PlayCommentaryAudio(loadedCommentary, audioClipStartTime, GlobalStateMachine.Instance.IsPlaying);
        }

        private Metadata CreateMockMetadata(VRRecorder.Core.Annotation commentary) {
            var fps = replayManager.GetMetadata()?.framesPerSecond ?? RecordingConfiguration.framesPerSecond;
            return new Metadata {
                firstFrameTimestamp = commentary.timestamp,
                clipLengthInSeconds = commentary.durationInSeconds,
                framesPerSecond = fps,
                totalFrameCount = Mathf.FloorToInt(commentary.durationInSeconds * fps)
            };
        }

        private void LoadCommentary(VRRecorder.Core.Annotation commentary) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.CommentaryConfiguration());
            loadedCommentary = commentary;
        }

        private void StartCommentaryAudio(VRRecorder.Core.Annotation commentary, float audioClipStartTime,
            bool isPlaying) {
            audioReplay.SetMuted(true);
            PlayCommentaryAudio(commentary, audioClipStartTime, isPlaying);
        }

        private void PlayGestureFrame() {
            var currentTimestamp = replayManager.ReplayTimeInSeconds;
            var timeIntoCommentary = currentTimestamp - loadedCommentary.timestamp;
            var fps = replayManager.GetMetadata()?.framesPerSecond ?? RecordingConfiguration.framesPerSecond;
            var frameIndexInCommentary = Mathf.FloorToInt(timeIntoCommentary * fps);

            var localIdx = -1;
            var batch = replayManager.Reader?.GetBatchForFrame(frameIndexInCommentary, loadedCommentary.fileName,
                out localIdx);

            if(batch != null) {
                gestureReplay.PlayNextKeyframe(batch, localIdx);
            }
        }

        private void ResetPlayState(Metadata data, float timestamp) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
            StopReplay();
            loadedCommentary = null;
        }

        #region Commentary Audio Playback

        private void PlayCommentaryAudio(VRRecorder.Core.Annotation commentary, float seekTime, bool play) {
            if(string.IsNullOrEmpty(commentary?.fileName)) return;

            var reader = replayManager?.Reader;
            var annotationName = commentary.fileName;

            // Resolve the actual audio fileName from the timeline to find the header
            string headerKey = null;
            if(reader != null) {
                var chunks = reader.Timeline.Chunks;
                foreach(var c in chunks) {
                    if(c.annotationName == annotationName && c.type == ChunkType.Audio) {
                        headerKey = c.audioFileName;
                        break;
                    }
                }
            }

            commentaryPlayback.Setup(reader, headerKey, commentary.durationInSeconds, seekTime,
                info => info.annotationName == annotationName && info.type == ChunkType.Audio);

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

            // Wait for primary playback to be ready before starting commentary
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
