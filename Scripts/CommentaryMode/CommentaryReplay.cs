using System;
using System.Collections.Generic;
using Concentus;
using Concentus.Structs;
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
        private Metadata annotationMetadata;
        private List<ReplayFrameBatch> _annotationBatches;
        private VRRecorder.Core.Annotation loadedCommentary;

        // --- Dedicated commentary audio ---
        private const int SAMPLE_RATE = 48000;
        private const int CHANNELS = 1;
        private const int PCM_BUFFER_SIZE = SAMPLE_RATE * 10;
        private AudioSource _commentaryAudioSource;
        private IOpusDecoder _commentaryDecoder;
        private Concentus.Oggfile.OpusOggReadStream _commentaryOggStream;
        private System.IO.MemoryStream _commentaryDataStream;
        private AudioClip _commentaryClip;
        private float[] _commentaryPcmBuffer;
        private int _commentaryPcmWritePos;
        private int _commentaryPcmReadPos;
        private int _commentaryPcmCount;
        private readonly object _commentaryDecodeLock = new();
        private bool _commentaryIsPlaying;

        private void Awake() {
            _commentaryPcmBuffer = new float[PCM_BUFFER_SIZE];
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
            
            if(loadedCommentary != null && commentaryToPlay != loadedCommentary) {
                ResetPlayState(metadata, currentTimestamp);
                commentaryToPlay = MotionDataUtils.TryGetCommentaryForTimestamp(metadata, currentTimestamp);
            }

            if(commentaryToPlay != null && commentaryToPlay != loadedCommentary) {
                LoadCommentary(commentaryToPlay);
                if(annotationMetadata != null) {
                    gestureReplay.StartReplay(annotationMetadata);
                    StartToPlayAudio(annotationMetadata, 0, true);
                }
            }
        }

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            if(loadedCommentary != null && annotationMetadata != null) {
                PlayGestureFrame();
            }
        }

        public override void EvaluateKeyframeAtIndex(Metadata metadata, int frameIndex) {
            var targetTimestamp = MotionDataUtils.GetTimestampForIndex(metadata, frameIndex);
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryForTimestamp(metadata, targetTimestamp);
            var isTargetFrameOutsideOfCommentary = !MotionDataUtils.TimestampWithinAnyCommentary(metadata, targetTimestamp) && loadedCommentary != null;
            var isTargetFrameInAnotherCommentary = commentaryToPlay != loadedCommentary && loadedCommentary != null;

            if(isTargetFrameOutsideOfCommentary || isTargetFrameInAnotherCommentary) {
                ResetPlayState(metadata, targetTimestamp);
            }
            
            if(commentaryToPlay != null && commentaryToPlay != loadedCommentary) {
                LoadCommentary(commentaryToPlay);
            }
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeJumping, Func<int, VRRecorder.Core.Frame?> getFrame) {
            if(loadedCommentary != null && annotationMetadata != null) {
                var motionData = replayManager.GetMotionData();
                var targetTimestamp = MotionDataUtils.GetTimestampForIndex(motionData, targetFrameIndex);
                var audioClipStartTime = targetTimestamp - loadedCommentary.timestamp;
                gestureReplay.StartReplay(annotationMetadata);
                PlayGestureFrame();
                PlayCommentaryAudio(annotationMetadata, audioClipStartTime, GlobalStateMachine.Instance.IsPlaying);
            }
        }
        
        private void LoadCommentary(VRRecorder.Core.Annotation commentary) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.CommentaryConfiguration());
            loadedCommentary = commentary;
            
            // Release previously loaded annotation batches
            ReleaseAnnotationBatches();
            
            // Load annotation data via the streaming reader (pooled batches)
            var result = replayManager.Reader?.ReadAnnotationData(commentary);
            if (result.HasValue) {
                annotationMetadata = result.Value.metadata;
                _annotationBatches = result.Value.frameBatches;
            } else {
                annotationMetadata = null;
                _annotationBatches = null;
            }
        }

        private void StartToPlayAudio(Metadata commentaryData, float audioClipStartTime, bool isPlaying) {
            if (commentaryData?.audioRecordings == null || commentaryData.audioRecordings.Count == 0) {
                Debug.LogWarning($"[CommentaryReplay] No audio found for commentary starting at {commentaryData?.firstFrameTimestamp:F2}");
                return;
            }

            // Mute primary audio and play commentary on the dedicated source
            audioReplay.SetMuted(true);
            PlayCommentaryAudio(commentaryData, audioClipStartTime, isPlaying);
        }

        private void PlayGestureFrame() {
            var currentTimestamp = replayManager.ReplayTimeInSeconds;
            var timeIntoCommentary = currentTimestamp - loadedCommentary.timestamp;
            var frameIndexInCommentary = Mathf.FloorToInt(timeIntoCommentary * annotationMetadata.framesPerSecond);
            if (frameIndexInCommentary >= annotationMetadata.totalFrameCount || frameIndexInCommentary < 0) return;

            // Look up the frame from annotation batches
            var frame = GetAnnotationFrame(frameIndexInCommentary);
            if (!frame.HasValue) return;

            // Find the batch and local index for gestureReplay
            if (_annotationBatches != null) {
                foreach (var batch in _annotationBatches) {
                    int localIdx = frameIndexInCommentary - batch.GlobalStartFrameIndex;
                    if (localIdx >= 0 && localIdx < batch.FrameCount) {
                        gestureReplay.PlayNextKeyframe(batch, localIdx);
                        return;
                    }
                }
            }
        }

        private VRRecorder.Core.Frame? GetAnnotationFrame(int frameIndex) {
            if (_annotationBatches == null) return null;
            foreach (var batch in _annotationBatches) {
                int localIdx = frameIndex - batch.GlobalStartFrameIndex;
                if (localIdx >= 0 && localIdx < batch.FrameCount)
                    return batch.Frames[localIdx];
            }
            return null;
        }

        private void ReleaseAnnotationBatches() {
            if (_annotationBatches != null && replayManager.Reader != null) {
                replayManager.Reader.ReleaseAnnotationBatches(_annotationBatches);
                _annotationBatches = null;
            }
        }
        
        private void ResetPlayState(Metadata data, float timestamp) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
            StopReplay(); // Stops commentary audio and unmutes primary
            loadedCommentary = null;
            ReleaseAnnotationBatches();
            annotationMetadata = null;
        }

        #region Commentary Audio Playback

        private void PlayCommentaryAudio(Metadata commentaryData, float seekTime, bool play) {
            if (commentaryData?.audioRecordings == null || commentaryData.audioRecordings.Count == 0) return;
            var recording = commentaryData.audioRecordings[0];
            if (recording?.data == null || recording.data.Length == 0) return;

            StopCommentaryAudio();
            InitCommentaryDecoder(recording.data, seekTime);
            DecodeCommentaryAhead(SAMPLE_RATE * 2);

            _commentaryClip = AudioClip.Create(
                "CommentaryAudio",
                (int)(recording.durationInSeconds * SAMPLE_RATE),
                CHANNELS,
                SAMPLE_RATE,
                true,
                OnCommentaryAudioRead
            );

            _commentaryAudioSource.clip = _commentaryClip;
            if (play) {
                _commentaryAudioSource.Play();
                _commentaryIsPlaying = true;
            }
        }

        private void StopCommentaryAudio() {
            _commentaryIsPlaying = false;
            if (_commentaryAudioSource != null) {
                _commentaryAudioSource.Stop();
                _commentaryAudioSource.clip = null;
            }
            CleanupCommentaryDecoder();
        }

        private void PauseCommentaryAudio() {
            if (_commentaryAudioSource != null && _commentaryAudioSource.isPlaying) {
                _commentaryAudioSource.Pause();
            }
            _commentaryIsPlaying = false;
        }

        private void Update() {
            if (!_commentaryIsPlaying) return;
            lock (_commentaryDecodeLock) {
                if (_commentaryPcmCount < PCM_BUFFER_SIZE / 2) {
                    DecodeCommentaryAhead(SAMPLE_RATE);
                }
            }
        }

        private void OnCommentaryAudioRead(float[] data) {
            lock (_commentaryDecodeLock) {
                for (int i = 0; i < data.Length; i++) {
                    if (_commentaryPcmCount > 0) {
                        data[i] = _commentaryPcmBuffer[_commentaryPcmReadPos];
                        _commentaryPcmReadPos = (_commentaryPcmReadPos + 1) % PCM_BUFFER_SIZE;
                        _commentaryPcmCount--;
                    } else {
                        data[i] = 0f;
                    }
                }
            }
        }

        private void InitCommentaryDecoder(byte[] oggData, float seekTime) {
            CleanupCommentaryDecoder();
            _commentaryDecoder = OpusCodecFactory.CreateDecoder(SAMPLE_RATE, CHANNELS);
            _commentaryDataStream = new System.IO.MemoryStream(oggData);

            try {
                _commentaryOggStream = new Concentus.Oggfile.OpusOggReadStream(_commentaryDecoder, _commentaryDataStream);
            } catch (Exception e) {
                Debug.LogError($"[CommentaryReplay] Failed to create Ogg stream: {e.Message}");
                CleanupCommentaryDecoder();
                return;
            }

            _commentaryPcmWritePos = 0;
            _commentaryPcmReadPos = 0;
            _commentaryPcmCount = 0;

            if (seekTime > 0f) {
                int samplesToSkip = (int)(seekTime * SAMPLE_RATE);
                int skipped = 0;
                while (skipped < samplesToSkip && _commentaryOggStream.HasNextPacket) {
                    var samples = _commentaryOggStream.DecodeNextPacket();
                    if (samples == null) break;
                    skipped += samples.Length;
                }
            }
        }

        private void DecodeCommentaryAhead(int samplesToDecode) {
            if (_commentaryOggStream == null) return;
            int decoded = 0;
            while (decoded < samplesToDecode && CommentaryOggHasNextPacket() && _commentaryPcmCount < PCM_BUFFER_SIZE - 960) {
                short[] samples;
                try {
                    samples = _commentaryOggStream.DecodeNextPacket();
                } catch {
                    break;
                }
                if (samples == null) break;

                for (int i = 0; i < samples.Length && _commentaryPcmCount < PCM_BUFFER_SIZE; i++) {
                    _commentaryPcmBuffer[_commentaryPcmWritePos] = samples[i] / 32768f;
                    _commentaryPcmWritePos = (_commentaryPcmWritePos + 1) % PCM_BUFFER_SIZE;
                    _commentaryPcmCount++;
                }
                decoded += samples.Length;
            }
        }

        private bool CommentaryOggHasNextPacket() {
            try {
                return _commentaryOggStream != null && _commentaryOggStream.HasNextPacket;
            } catch {
                return false;
            }
        }

        private void CleanupCommentaryDecoder() {
            _commentaryOggStream = null;
            _commentaryDataStream?.Dispose();
            _commentaryDataStream = null;
            _commentaryDecoder = null;
            _commentaryPcmWritePos = 0;
            _commentaryPcmReadPos = 0;
            _commentaryPcmCount = 0;
        }

        #endregion
    }
}
