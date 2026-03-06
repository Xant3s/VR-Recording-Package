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
        private AudioSource _commentaryAudioSource;
        private AudioClip _commentaryClip;
        private AudioDecoder _commentaryDecoder;
        private string _targetAudioFileName;
        private string _targetAnnotationName;
        private int _expectedDataChunks;
        private int _receivedDataChunks;
        private Coroutine _playCoroutine;

        public override bool IsReady => _commentaryDecoder == null ||
                                        _commentaryDecoder.PCMCount >= AudioDecoder.SAMPLE_RATE ||
                                        _commentaryDecoder.IsEOF;

        private void Awake() {
            _commentaryAudioSource = gameObject.AddComponent<AudioSource>();
            _commentaryAudioSource.playOnAwake = false;
            _commentaryAudioSource.loop = false;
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
                    framesPerSecond = replayManager.GetMetadata()?.framesPerSecond ?? 30,
                    totalFrameCount = Mathf.FloorToInt(commentaryToPlay.durationInSeconds *
                                                       (replayManager.GetMetadata()?.framesPerSecond ?? 30))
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
                    framesPerSecond = replayManager.GetMetadata()?.framesPerSecond ?? 30,
                    totalFrameCount = Mathf.FloorToInt(commentaryToPlay.durationInSeconds *
                                                       (replayManager.GetMetadata()?.framesPerSecond ?? 30))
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
                    framesPerSecond = metadata?.framesPerSecond ?? 30,
                    totalFrameCount =
                        Mathf.FloorToInt(loadedCommentary.durationInSeconds * (metadata?.framesPerSecond ?? 30))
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
            var fps = replayManager.GetMetadata()?.framesPerSecond ?? 30;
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
            _targetAnnotationName = commentary.fileName; // The .binrec name
            _expectedDataChunks = 0;
            _receivedDataChunks = 0;

            _commentaryDecoder = new AudioDecoder(seekTime);

            if(replayManager?.Reader != null) {
                _expectedDataChunks = CountDataChunks(_targetAnnotationName);

                // Resolve the ACTUAL audio filename (.opus) from the timeline to find the header
                _targetAudioFileName = null;
                var chunks = replayManager.Reader.Timeline.Chunks;
                foreach(var c in chunks) {
                    if(c.AnnotationName == _targetAnnotationName && c.Type == ChunkType.Audio) {
                        _targetAudioFileName = c.AudioFileName;
                        break;
                    }
                }

                var hasHeader = false;
                if(!string.IsNullOrEmpty(_targetAudioFileName) &&
                   replayManager.Reader.AudioHeaders.TryGetValue(_targetAudioFileName, out var headerData)) {
                    _commentaryDecoder.PushChunk(headerData.Buffer, headerData.Length);
                    hasHeader = true;
                }

                if(_expectedDataChunks == 0 && hasHeader) {
                    _commentaryDecoder.MarkComplete();
                }

                replayManager.Reader.SubscribeToAudioChunks(OnChunkLoaded);
            }

            _commentaryDuration = commentary.durationInSeconds;
            if(play) {
                if(_playCoroutine != null) StopCoroutine(_playCoroutine);
                _playCoroutine = StartCoroutine(WaitAndPlayCommentary());
            }
        }

        private float _commentaryDuration;

        private System.Collections.IEnumerator WaitAndPlayCommentary() {
            var timeout = 2f;
            while(_commentaryDecoder != null && _commentaryDecoder.PCMCount < AudioDecoder.SAMPLE_RATE &&
                  !_commentaryDecoder.IsEOF && timeout > 0) {
                timeout -= Time.deltaTime;
                yield return null;
            }

            // --- CRITICAL SYNC ---
            while(replayManager != null && !replayManager.IsPlaybackReady) {
                yield return null;
            }

            if(_commentaryDecoder != null && _commentaryAudioSource != null) {
                if(!_commentaryAudioSource.isPlaying) {
                    _commentaryDecoder.HasStartedPlayback = true;
                    _commentaryClip = AudioClip.Create(
                        "CommentaryAudio",
                        (int)(_commentaryDuration * AudioDecoder.SAMPLE_RATE),
                        AudioDecoder.CHANNELS,
                        AudioDecoder.SAMPLE_RATE,
                        true,
                        _commentaryDecoder.OnAudioRead
                    );
                    _commentaryAudioSource.clip = _commentaryClip;
                    _commentaryAudioSource.Play();
                }
            }

            _playCoroutine = null;
        }

        private void OnChunkLoaded(PlaybackChunkInfo info, StreamingRecordingReader.AudioChunkData data) {
            if(info.AnnotationName == _targetAnnotationName && info.Type == ChunkType.Audio) {
                _commentaryDecoder?.PushChunk(data.Buffer, data.Length);
                _receivedDataChunks++;
                if(_receivedDataChunks >= _expectedDataChunks) {
                    _commentaryDecoder?.MarkComplete();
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
                if(c.Type == ChunkType.Audio) {
                    var match = (c.AnnotationName == annotationName);
                    if(match && !c.IsHeaderChunk) {
                        count++;
                    }
                }
            }

            return count;
        }

        private void StopCommentaryAudio() {
            if(_commentaryAudioSource != null) {
                _commentaryAudioSource.Stop();
                _commentaryAudioSource.clip = null;
            }

            if(replayManager?.Reader != null) {
                replayManager.Reader.UnsubscribeFromAudioChunks(OnChunkLoaded);
            }

            if(_playCoroutine != null) {
                StopCoroutine(_playCoroutine);
                _playCoroutine = null;
            }

            _commentaryDecoder?.Dispose();
            _commentaryDecoder = null;
            _targetAudioFileName = null;
        }

        private void PauseCommentaryAudio() {
            if(_commentaryAudioSource != null && _commentaryAudioSource.isPlaying) {
                _commentaryAudioSource.Pause();
            }
        }

        #endregion
    }
}