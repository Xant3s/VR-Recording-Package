using System;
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

        // --- Dedicated commentary audio ---
        private AudioSource commentaryAudioSource;
        private AudioClip commentaryClip;
        private AudioDecoder commentaryDecoder;
        private string targetAudioFileName;
        private string targetAnnotationName;
        private int expectedDataChunks;
        private int receivedDataChunks;
        private Coroutine playCoroutine;

        public override bool IsReady => commentaryDecoder == null ||
                                        commentaryDecoder.PCMCount >= AudioDecoder.sampleRate ||
                                        commentaryDecoder.IsEof;

        private void Awake() {
            commentaryAudioSource = gameObject.AddComponent<AudioSource>();
            commentaryAudioSource.playOnAwake = false;
            commentaryAudioSource.loop = false;
        }

        public override void StopReplay() {
            StopCommentaryAudio();
            audioReplay.SetMuted(false);
            gestureReplay.StopReplay();
        }

        public override void Pause() {
            PauseCommentaryAudio();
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

                // Construct a mock Metadata object for GestureReplay which still requires one
                var mockMetadata = new Metadata {
                    firstFrameTimestamp = commentaryToPlay.timestamp,
                    clipLengthInSeconds = commentaryToPlay.durationInSeconds,
                    framesPerSecond = replayManager.GetMetadata()?.framesPerSecond ?? RecordingConfiguration.framesPerSecond,
                    totalFrameCount = Mathf.FloorToInt(commentaryToPlay.durationInSeconds *
                                                       (replayManager.GetMetadata()?.framesPerSecond ?? RecordingConfiguration.framesPerSecond))
                };


                gestureReplay.StartReplay(mockMetadata);
                StartToPlayAudio(commentaryToPlay, 0, GlobalStateMachine.Instance.IsPlaying);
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

                var mockMetadata = new Metadata {
                    firstFrameTimestamp = commentaryToPlay.timestamp,
                    clipLengthInSeconds = commentaryToPlay.durationInSeconds,
                    framesPerSecond = replayManager.GetMetadata()?.framesPerSecond ?? RecordingConfiguration.framesPerSecond,
                    totalFrameCount = Mathf.FloorToInt(commentaryToPlay.durationInSeconds *
                                                       (replayManager.GetMetadata()?.framesPerSecond ?? RecordingConfiguration.framesPerSecond))
                };

                gestureReplay.StartReplay(mockMetadata);
                StartToPlayAudio(commentaryToPlay, 0, GlobalStateMachine.Instance.IsPlaying);
            }
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeJumping,
            Func<int, VRRecorder.Core.Frame?> getFrame) {
            if(loadedCommentary != null) {
                var metadata = replayManager.GetMetadata();

                var mockMetadata = new Metadata {
                    firstFrameTimestamp = loadedCommentary.timestamp,
                    clipLengthInSeconds = loadedCommentary.durationInSeconds,
                    framesPerSecond = metadata?.framesPerSecond ?? RecordingConfiguration.framesPerSecond,
                    totalFrameCount =
                        Mathf.FloorToInt(loadedCommentary.durationInSeconds * (metadata?.framesPerSecond ?? RecordingConfiguration.framesPerSecond))
                };

                var targetTimestamp = MetadataUtils.GetTimestampForIndex(metadata, targetFrameIndex);
                var audioClipStartTime = targetTimestamp - loadedCommentary.timestamp;
                gestureReplay.StartReplay(mockMetadata);
                PlayGestureFrame();
                PlayCommentaryAudio(loadedCommentary, audioClipStartTime, GlobalStateMachine.Instance.IsPlaying);
            }
        }

        private void LoadCommentary(VRRecorder.Core.Annotation commentary) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.CommentaryConfiguration());
            loadedCommentary = commentary;
        }

        private void StartToPlayAudio(VRRecorder.Core.Annotation commentary, float audioClipStartTime, bool isPlaying) {
            // Mute primary audio and play commentary on the dedicated source
            audioReplay.SetMuted(true);
            PlayCommentaryAudio(commentary, audioClipStartTime, isPlaying);
        }

        private void PlayGestureFrame() {
            var currentTimestamp = replayManager.ReplayTimeInSeconds;
            var timeIntoCommentary = currentTimestamp - loadedCommentary.timestamp;
            var fps = replayManager.GetMetadata()?.framesPerSecond ?? RecordingConfiguration.framesPerSecond;
            var frameIndexInCommentary = Mathf.FloorToInt(timeIntoCommentary * fps);

            // Look up the batch globally using the new timeline filter
            var localIdx = -1;
            var batch = replayManager.Reader?.GetBatchForFrame(frameIndexInCommentary, loadedCommentary.fileName,
                out localIdx);

            if(batch != null) {
                gestureReplay.PlayNextKeyframe(batch, localIdx);
            }
        }

        private void ResetPlayState(Metadata data, float timestamp) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
            StopReplay(); // Stops commentary audio and unmutes primary
            loadedCommentary = null;
        }

        #region Commentary Audio Playback

        private void PlayCommentaryAudio(VRRecorder.Core.Annotation commentary, float seekTime, bool play) {
            if(string.IsNullOrEmpty(commentary?.fileName)) return;

            StopCommentaryAudio();
            targetAnnotationName = commentary.fileName; // The .binrec name
            expectedDataChunks = 0;
            receivedDataChunks = 0;

            commentaryDecoder = new AudioDecoder(seekTime);

            if(replayManager?.Reader != null) {
                expectedDataChunks = CountDataChunks(targetAnnotationName);

                // Resolve the ACTUAL audio filename (.opus) from the timeline to find the header
                targetAudioFileName = null;
                var chunks = replayManager.Reader.Timeline.Chunks;
                foreach(var c in chunks) {
                    if(c.annotationName == targetAnnotationName && c.type == ChunkType.Audio) {
                        targetAudioFileName = c.audioFileName;
                        break;
                    }
                }

                var hasHeader = false;
                if(!string.IsNullOrEmpty(targetAudioFileName) &&
                   replayManager.Reader.AudioHeaders.TryGetValue(targetAudioFileName, out var headerData)) {
                    commentaryDecoder.PushChunk(headerData.buffer, headerData.length);
                    hasHeader = true;
                }

                if(expectedDataChunks == 0 && hasHeader) {
                    commentaryDecoder.MarkComplete();
                }

                replayManager.Reader.SubscribeToAudioChunks(OnChunkLoaded);
            }

            commentaryDuration = commentary.durationInSeconds;
            if(play) {
                if(playCoroutine != null) StopCoroutine(playCoroutine);
                playCoroutine = StartCoroutine(WaitAndPlayCommentary());
            }
        }

        private float commentaryDuration;

        private System.Collections.IEnumerator WaitAndPlayCommentary() {
            var timeout = 2f;
            while(commentaryDecoder != null && commentaryDecoder.PCMCount < AudioDecoder.sampleRate &&
                  !commentaryDecoder.IsEof && timeout > 0) {
                timeout -= Time.deltaTime;
                yield return null;
            }

            // --- CRITICAL SYNC ---
            while(replayManager != null && !replayManager.IsPlaybackReady) {
                yield return null;
            }

            if(commentaryDecoder != null && commentaryAudioSource != null) {
                if(!commentaryAudioSource.isPlaying) {
                    commentaryDecoder.HasStartedPlayback = true;
                    commentaryClip = AudioClip.Create(
                        "CommentaryAudio",
                        (int)(commentaryDuration * AudioDecoder.sampleRate),
                        AudioDecoder.channels,
                        AudioDecoder.sampleRate,
                        true,
                        commentaryDecoder.OnAudioRead
                    );
                    commentaryAudioSource.clip = commentaryClip;
                    commentaryAudioSource.Play();
                }
            }

            playCoroutine = null;
        }

        private void OnChunkLoaded(PlaybackChunkInfo info, StreamingRecordingReader.AudioChunkData data) {
            if(info.annotationName == targetAnnotationName && info.type == ChunkType.Audio) {
                commentaryDecoder?.PushChunk(data.buffer, data.length);
                receivedDataChunks++;
                if(receivedDataChunks >= expectedDataChunks) {
                    commentaryDecoder?.MarkComplete();
                }
            }
        }

        private int CountDataChunks(string annotationName) {
            var chunks = replayManager.Reader.Timeline.Chunks;
            if(chunks == null) {
                return 0;
            }

            var count = 0;
            for(var i = 0; i < chunks.Length; i++) {
                var c = chunks[i];
                if(c.type == ChunkType.Audio) {
                    var match = (c.annotationName == annotationName);
                    if(match && !c.isHeaderChunk) {
                        count++;
                    }
                }
            }

            return count;
        }

        private void StopCommentaryAudio() {
            if(commentaryAudioSource != null) {
                commentaryAudioSource.Stop();
                commentaryAudioSource.clip = null;
            }

            if(replayManager?.Reader != null) {
                replayManager.Reader.UnsubscribeFromAudioChunks(OnChunkLoaded);
            }

            if(playCoroutine != null) {
                StopCoroutine(playCoroutine);
                playCoroutine = null;
            }

            commentaryDecoder?.Dispose();
            commentaryDecoder = null;
            targetAudioFileName = null;
        }

        private void PauseCommentaryAudio() {
            if(commentaryAudioSource != null && commentaryAudioSource.isPlaying) {
                commentaryAudioSource.Pause();
            }
        }

        #endregion
    }
}