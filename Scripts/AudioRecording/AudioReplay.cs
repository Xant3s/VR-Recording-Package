using Core;
using UnityEngine;
using VRRecorder.Core;
using System;
using VRRecorder.Binary;
using VRRecorder.Utils;
using Metadata = VRRecorder.Core.Metadata;

namespace VRRecorder.AudioRecording {
    /// <summary>
    /// Audio playback for streaming replay.
    /// Decodes Opus/Ogg audio from streaming chunks and feeds it to a Unity AudioSource.
    /// Uses AudioClip.Create with PCMReaderCallback for streaming decode.
    /// </summary>
    public class AudioReplay : Player {
        [SerializeField] private AudioSource audioSource;

        private string _targetAudioFileName;
        private AudioClip _clip;
        private readonly object _decodeLock = new();
        public int PCMCount { get { lock(_decodeLock) return _pcmCount; } }
        private int _pcmCount;
        private AudioDecoder _audioDecoder;
        private ReplayManager _replayManager;
        private int _expectedDataChunks;
        private int _receivedDataChunks;
        private Coroutine _playCoroutine;

        public override bool IsReady => _audioDecoder == null || _audioDecoder.PCMCount >= AudioDecoder.SAMPLE_RATE / 5 || _audioDecoder.IsEOF;

        private void Awake() {
            if (audioSource == null) {
                audioSource = GetComponent<AudioSource>();
            }
            _replayManager = FindObjectOfType<ReplayManager>();
        }

        public override void EvaluateNextKeyframe(Metadata metadata, int frameIndex) {
            // AudioReplay currently relies on continuous streaming + Unity AudioClip internally, 
            // so we generally do not need to seek per frame unless the user actually jumps.
            // If the time gets wildly out of sync, we could theoretically seek, but realistically
            // the AudioSource keeps its own time.
        }

        public override void StartReplay(Metadata metadata) {
            float replayTime = _replayManager != null ? _replayManager.ReplayTimeInSeconds : 0f;
            Debug.Log($"[AudioReplay] StartReplay called. ReplayTime: {replayTime}, Meta recordings: {metadata?.audioRecordings?.Count ?? 0}");
            if (metadata?.audioRecordings == null || metadata.audioRecordings.Count == 0) return;

            Core.AudioRecording target = null;
            foreach (var r in metadata.audioRecordings) {
                if (replayTime >= r.timestamp && replayTime < r.timestamp + r.durationInSeconds) {
                    target = r;
                    break;
                }
            }

            if (target != null) {
                float relativeSeek = replayTime - target.timestamp;
                PlayAudioRecording(target.fileName, target.durationInSeconds, relativeSeek, true);
            } else {
                // Default to first recording if none exactly match (e.g. at timestamp 0)
                PlayAudioRecording(metadata.audioRecordings[0].fileName, metadata.audioRecordings[0].durationInSeconds, 0, true);
            }
        }

        public override void Pause() {
            if (audioSource != null && audioSource.isPlaying) {
                audioSource.Pause();
            }
        }

        public void SetMuted(bool muted) {
            if (audioSource != null) {
                audioSource.mute = muted;
            }
        }

        public override void StopReplay() {
            if (audioSource != null) {
                audioSource.Stop();
                audioSource.clip = null;
            }
            if (_replayManager?.Reader != null) {
                _replayManager.Reader.UnsubscribeFromAudioChunks(OnChunkLoaded);
            }
            if (_playCoroutine != null) {
                StopCoroutine(_playCoroutine);
                _playCoroutine = null;
            }
            _audioDecoder?.Dispose();
            _audioDecoder = null;
            _targetAudioFileName = null;
        }

        public void PlayAudioRecording(string fileName, float durationInSeconds, float seekTime, bool play) {
            Debug.Log($"[AudioReplay] PlayAudioRecording called for '{fileName}', duration: {durationInSeconds}, seekTime: {seekTime}");
            if (string.IsNullOrEmpty(fileName)) return;

            StopReplay();
            _targetAudioFileName = fileName;

            _audioDecoder = new AudioDecoder(seekTime);
            _expectedDataChunks = 0;
            _receivedDataChunks = 0;

            // Push header chunk if available and subscribe to future chunks
            if (_replayManager?.Reader != null) {
                _expectedDataChunks = CountDataChunks(fileName);

                bool hasHeader = false;
                if (_replayManager.Reader.AudioHeaders.TryGetValue(fileName, out var headerData)) {
                    Debug.Log($"[AudioReplay] Found cached header. Pushing {headerData.Length} bytes.");
                    _audioDecoder.PushChunk(headerData.Buffer, headerData.Length);
                    hasHeader = true;
                } else {
                    Debug.LogWarning($"[AudioReplay] No cached header found for {fileName}!");
                }

                if (_expectedDataChunks == 0 && hasHeader) {
                    Debug.Log($"[AudioReplay] No data chunks expected and header pushed, marking stream complete.");
                    _audioDecoder.MarkComplete();
                } else if (_expectedDataChunks == 0 && !hasHeader) {
                    Debug.LogWarning($"[AudioReplay] No data chunks expected and NO header found. Stream may hang.");
                }

                Debug.Log($"[AudioReplay] Subscribing to stream chunks...");
                _replayManager.Reader.SubscribeToAudioChunks(OnChunkLoaded);
            }

            _clip = AudioClip.Create(
                "StreamingAudio",
                (int)(durationInSeconds * AudioDecoder.SAMPLE_RATE),
                AudioDecoder.CHANNELS,
                AudioDecoder.SAMPLE_RATE,
                true,
                _audioDecoder.OnAudioRead
            );

            audioSource.clip = _clip;
            audioSource.loop = false;
            
            if (play) {
                if (_playCoroutine != null) StopCoroutine(_playCoroutine);
                _playCoroutine = StartCoroutine(WaitAndPlay());
            }
        }

        private System.Collections.IEnumerator WaitAndPlay() {
            float startTimeInReplay = _replayManager != null ? _replayManager.ReplayTimeInSeconds : 0f;
            Debug.Log($"[AudioReplay] WaitAndPlay started at {startTimeInReplay}s. Waiting for decoder buffer... (Target: {AudioDecoder.SAMPLE_RATE / 5})");
            float timeout = 2f;
            while (_audioDecoder != null && _audioDecoder.PCMCount < AudioDecoder.SAMPLE_RATE / 5 && timeout > 0) {
                timeout -= Time.deltaTime;
                yield return null;
            }

            // --- CRITICAL SYNC ---
            // Wait for ReplayManager to actually START the clock
            while (_replayManager != null && !_replayManager.IsPlaybackReady) {
                yield return null;
            }

            if (_audioDecoder != null && audioSource != null) {
                if (!audioSource.isPlaying) {
                    _audioDecoder.HasStartedPlayback = true;
                    audioSource.Play();
                    Debug.Log($"[AudioReplay] Buffer ready ({_audioDecoder.PCMCount} samples). Started playback.");
                }
            } else {
                Debug.LogWarning($"[AudioReplay] WaitAndPlay exited early (decoder null: {_audioDecoder == null}, source null: {audioSource == null})");
            }
            _playCoroutine = null;
        }

        private void OnChunkLoaded(PlaybackChunkInfo info, StreamingRecordingReader.AudioChunkData data) {
            if (info.AudioFileName == _targetAudioFileName) {
                if (info.IsHeaderChunk) {
                    Debug.Log($"[AudioReplay] Ignored streaming chunk because it is the header chunk (already pushed).");
                } else {
                    Debug.Log($"[AudioReplay] Received valid streaming audio chunk. Pushing {data.Length} bytes. ({_receivedDataChunks + 1}/{_expectedDataChunks})");
                    _audioDecoder?.PushChunk(data.Buffer, data.Length);
                    _receivedDataChunks++;
                    if (_receivedDataChunks >= _expectedDataChunks) {
                        Debug.Log($"[AudioReplay] All audio data chunks received, marking stream complete.");
                        _audioDecoder?.MarkComplete();
                    }
                }
            }
        }

        private int CountDataChunks(string fileName) {
            var chunks = _replayManager.Reader.Timeline.Chunks;
            if (chunks == null) {
                Debug.LogWarning("[AudioReplay] Timeline chunks are null in CountDataChunks!");
                return 0;
            }
            int count = 0;
            for (int i = 0; i < chunks.Length; i++) {
                var c = chunks[i];
                if (c.Type == Binary.ChunkType.Audio) {
                    bool match = (c.AudioFileName == fileName);
                    // Debug.Log($"[AudioReplay] Checking Audio Chunk {i}: File={c.AudioFileName}, Header={c.IsHeaderChunk}, Match={match}");
                    if (match && !c.IsHeaderChunk) {
                        count++;
                        // Debug.Log($"[AudioReplay] Found data chunk for {fileName} at timeline index {i}");
                    }
                }
            }
            Debug.Log($"[AudioReplay] Total expected audio data chunks for '{fileName}': {count}");
            return count;
        }

        public void JumpToTime(float timeInSeconds, Metadata metadata, bool play) {
            if (metadata?.audioRecordings == null || metadata.audioRecordings.Count == 0) {
                StopReplay();
                return;
            }

            Core.AudioRecording targetRecording = null;
            foreach (var audio in metadata.audioRecordings) {
                float audioEnd = audio.timestamp + audio.durationInSeconds;
                if (timeInSeconds >= audio.timestamp && timeInSeconds < audioEnd) {
                    targetRecording = audio;
                    break;
                }
            }

            if (targetRecording == null) {
                StopReplay();
                return;
            }

            float seekIntoRecording = timeInSeconds - targetRecording.timestamp;
            PlayAudioRecording(targetRecording.fileName, targetRecording.durationInSeconds, seekIntoRecording, play);
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeJumping, Func<int, VRRecorder.Core.Frame?> getFrame) {
            var motionData = _replayManager?.GetMotionData();
            if (motionData == null) return;
            var targetTime = MotionDataUtils.GetTimestampForIndex(motionData, targetFrameIndex);
            JumpToTime(targetTime, motionData, GlobalStateMachine.Instance.IsPlaying);
        }

        private void OnDestroy() {
            StopReplay();
        }
    }
}
