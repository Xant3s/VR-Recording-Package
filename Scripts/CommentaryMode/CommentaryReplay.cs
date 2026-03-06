using System;
using System.Collections.Generic;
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

        public override bool IsReady => _commentaryDecoder == null || _commentaryDecoder.PCMCount >= AudioDecoder.SAMPLE_RATE / 5 || _commentaryDecoder.IsEOF;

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
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryForTimestamp(metadata, currentTimestamp);
            
            if(loadedCommentary != null && (commentaryToPlay == null || commentaryToPlay.fileName != loadedCommentary.fileName)) {
                ResetPlayState(metadata, currentTimestamp);
                commentaryToPlay = MotionDataUtils.TryGetCommentaryForTimestamp(metadata, currentTimestamp);
            }

            if(commentaryToPlay != null && (loadedCommentary == null || commentaryToPlay.fileName != loadedCommentary.fileName)) {
                LoadCommentary(commentaryToPlay);
                
                // Construct a mock Metadata object for GestureReplay which still requires one
                var mockMetadata = new Metadata {
                    firstFrameTimestamp = commentaryToPlay.timestamp,
                    clipLengthInSeconds = commentaryToPlay.durationInSeconds,
                    framesPerSecond = replayManager.GetMotionData()?.framesPerSecond ?? 30,
                    totalFrameCount = Mathf.FloorToInt(commentaryToPlay.durationInSeconds * (replayManager.GetMotionData()?.framesPerSecond ?? 30))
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
            var targetTimestamp = MotionDataUtils.GetTimestampForIndex(metadata, frameIndex);
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryForTimestamp(metadata, targetTimestamp);
            var isTargetFrameOutsideOfCommentary = !MotionDataUtils.TimestampWithinAnyCommentary(metadata, targetTimestamp) && loadedCommentary != null;
            var isTargetFrameInAnotherCommentary = (commentaryToPlay == null || (loadedCommentary != null && commentaryToPlay.fileName != loadedCommentary.fileName)) && loadedCommentary != null;

            if(isTargetFrameOutsideOfCommentary || isTargetFrameInAnotherCommentary) {
                ResetPlayState(metadata, targetTimestamp);
            }
            
            if(commentaryToPlay != null && (loadedCommentary == null || commentaryToPlay.fileName != loadedCommentary.fileName)) {
                LoadCommentary(commentaryToPlay);

                var mockMetadata = new Metadata {
                    firstFrameTimestamp = commentaryToPlay.timestamp,
                    clipLengthInSeconds = commentaryToPlay.durationInSeconds,
                    framesPerSecond = replayManager.GetMotionData()?.framesPerSecond ?? 30,
                    totalFrameCount = Mathf.FloorToInt(commentaryToPlay.durationInSeconds * (replayManager.GetMotionData()?.framesPerSecond ?? 30))
                };
                
                gestureReplay.StartReplay(mockMetadata);
                StartToPlayAudio(commentaryToPlay, 0, GlobalStateMachine.Instance.IsPlaying);
            }
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeJumping, Func<int, VRRecorder.Core.Frame?> getFrame) {
            if(loadedCommentary != null) {
                var motionData = replayManager.GetMotionData();
                
                var mockMetadata = new Metadata {
                    firstFrameTimestamp = loadedCommentary.timestamp,
                    clipLengthInSeconds = loadedCommentary.durationInSeconds,
                    framesPerSecond = motionData?.framesPerSecond ?? 30,
                    totalFrameCount = Mathf.FloorToInt(loadedCommentary.durationInSeconds * (motionData?.framesPerSecond ?? 30))
                };
                
                var targetTimestamp = MotionDataUtils.GetTimestampForIndex(motionData, targetFrameIndex);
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
            var fps = replayManager.GetMotionData()?.framesPerSecond ?? 30;
            var frameIndexInCommentary = Mathf.FloorToInt(timeIntoCommentary * fps);
            
            // Look up the batch globally using the new timeline filter
            int localIdx = -1;
            var batch = replayManager.Reader?.GetBatchForFrame(frameIndexInCommentary, loadedCommentary.fileName, out localIdx);
            
            if (batch != null) {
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
            Debug.Log($"[CommentaryReplay] PlayCommentaryAudio called for '{commentary?.fileName}', seekTime: {seekTime}");
            if (string.IsNullOrEmpty(commentary?.fileName)) return;

            StopCommentaryAudio();
            _targetAnnotationName = commentary.fileName; // The .binrec name
            _expectedDataChunks = 0;
            _receivedDataChunks = 0;

            _commentaryDecoder = new AudioDecoder(seekTime);

            if (replayManager?.Reader != null) {
                _expectedDataChunks = CountDataChunks(_targetAnnotationName);
                Debug.Log($"[CommentaryReplay] Expected data chunks: {_expectedDataChunks}");

                // Resolve the ACTUAL audio filename (.opus) from the timeline to find the header
                _targetAudioFileName = null;
                var chunks = replayManager.Reader.Timeline.Chunks;
                foreach(var c in chunks) {
                    if (c.AnnotationName == _targetAnnotationName && c.Type == VRRecorder.Binary.ChunkType.Audio) {
                        _targetAudioFileName = c.AudioFileName;
                        break;
                    }
                }

                bool hasHeader = false;
                if (!string.IsNullOrEmpty(_targetAudioFileName) && replayManager.Reader.AudioHeaders.TryGetValue(_targetAudioFileName, out var headerData)) {
                    Debug.Log($"[CommentaryReplay] Found header for {_targetAudioFileName}: {headerData.Length} bytes.");
                    _commentaryDecoder.PushChunk(headerData.Buffer, headerData.Length);
                    hasHeader = true;
                } else {
                    Debug.LogWarning($"[CommentaryReplay] NO HEADER found for {_targetAudioFileName} (annotation: {_targetAnnotationName})!");
                }

                if (_expectedDataChunks == 0 && hasHeader) {
                    Debug.Log($"[CommentaryReplay] No data chunks expected and header pushed, marking stream complete.");
                    _commentaryDecoder.MarkComplete();
                } else if (_expectedDataChunks == 0 && !hasHeader) {
                    Debug.LogWarning($"[CommentaryReplay] No data chunks expected and NO header found for annotation {_targetAnnotationName}. Stream may hang.");
                }

                replayManager.Reader.SubscribeToAudioChunks(OnChunkLoaded);
            }

            _commentaryClip = AudioClip.Create(
                "CommentaryAudio",
                (int)(commentary.durationInSeconds * AudioDecoder.SAMPLE_RATE),
                AudioDecoder.CHANNELS,
                AudioDecoder.SAMPLE_RATE,
                true,
                _commentaryDecoder.OnAudioRead
            );

            _commentaryAudioSource.clip = _commentaryClip;
            if (play) {
                if (_playCoroutine != null) StopCoroutine(_playCoroutine);
                _playCoroutine = StartCoroutine(WaitAndPlayCommentary());
            }
        }

        private System.Collections.IEnumerator WaitAndPlayCommentary() {
            float startTimeInReplay = replayManager != null ? replayManager.ReplayTimeInSeconds : 0f;
            Debug.Log($"[CommentaryReplay] WaitAndPlayCommentary started at {startTimeInReplay}s. Waiting for decoder buffer...");
            float timeout = 2f;
            while (_commentaryDecoder != null && _commentaryDecoder.PCMCount < AudioDecoder.SAMPLE_RATE / 5 && timeout > 0) {
                timeout -= Time.deltaTime;
                yield return null;
            }

            // --- CRITICAL SYNC ---
            while (replayManager != null && !replayManager.IsPlaybackReady) {
                yield return null;
            }

            if (_commentaryDecoder != null && _commentaryAudioSource != null) {
                if (!_commentaryAudioSource.isPlaying) {
                    _commentaryDecoder.HasStartedPlayback = true;
                    _commentaryAudioSource.Play();
                    Debug.Log($"[CommentaryReplay] Buffer ready ({_commentaryDecoder.PCMCount} samples). Started playback.");
                }
            } else {
                Debug.LogWarning($"[CommentaryReplay] WaitAndPlayCommentary exited early (decoder null: {_commentaryDecoder == null}, source null: {_commentaryAudioSource == null})");
            }
            _playCoroutine = null;
        }

        private void OnChunkLoaded(PlaybackChunkInfo info, StreamingRecordingReader.AudioChunkData data) {
            // Commentary chunks are identified by AnnotationName in the timeline
            if (info.AnnotationName == _targetAnnotationName && info.Type == VRRecorder.Binary.ChunkType.Audio) {
                if (info.IsHeaderChunk) {
                    // Ignored
                } else {
                    Debug.Log($"[CommentaryReplay] Pushing data chunk to decoder: {data.Length} bytes. ({_receivedDataChunks + 1}/{_expectedDataChunks})");
                    _commentaryDecoder?.PushChunk(data.Buffer, data.Length);
                    _receivedDataChunks++;
                    if (_receivedDataChunks >= _expectedDataChunks) {
                        Debug.Log($"[CommentaryReplay] All data chunks received. Marking complete.");
                        _commentaryDecoder?.MarkComplete();
                    }
                }
            }
        }

        private int CountDataChunks(string annotationName) {
            var chunks = replayManager.Reader.Timeline.Chunks;
            if (chunks == null) {
                Debug.LogWarning("[CommentaryReplay] Timeline chunks are null in CountDataChunks!");
                return 0;
            }
            int count = 0;
            for (int i = 0; i < chunks.Length; i++) {
                var c = chunks[i];
                if (c.Type == VRRecorder.Binary.ChunkType.Audio) {
                    bool match = (c.AnnotationName == annotationName);
                    // Debug.Log($"[CommentaryReplay] Checking Audio Chunk {i}: Annot={c.AnnotationName}, Header={c.IsHeaderChunk}, Match={match}");
                    if (match && !c.IsHeaderChunk) {
                        count++;
                    }
                }
            }
            Debug.Log($"[CommentaryReplay] Total expected audio data chunks for '{annotationName}': {count}");
            return count;
        }

        private void StopCommentaryAudio() {
            Debug.Log("[CommentaryReplay] StopCommentaryAudio called.");
            if (_commentaryAudioSource != null) {
                _commentaryAudioSource.Stop();
                _commentaryAudioSource.clip = null;
            }
            if (replayManager?.Reader != null) {
                replayManager.Reader.UnsubscribeFromAudioChunks(OnChunkLoaded);
            }
            if (_playCoroutine != null) {
                StopCoroutine(_playCoroutine);
                _playCoroutine = null;
            }
            _commentaryDecoder?.Dispose();
            _commentaryDecoder = null;
            _targetAudioFileName = null;
        }

        private void PauseCommentaryAudio() {
            if (_commentaryAudioSource != null && _commentaryAudioSource.isPlaying) {
                _commentaryAudioSource.Pause();
            }
        }

        #endregion
    }
}
