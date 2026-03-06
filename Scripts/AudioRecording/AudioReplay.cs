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
        private AudioDecoder _audioDecoder;
        private ReplayManager _replayManager;
        private int _expectedDataChunks;
        private int _receivedDataChunks;
        private float _clipDurationInSeconds;
        private Coroutine _seekCoroutine;

        // Unity's AudioClip.Create with stream=true synchronously pre-fills an internal ring
        // buffer by calling OnAudioRead multiple times. We must have enough decoded PCM to
        // satisfy this pre-fill, otherwise silence gets baked into the buffer causing an
        // audible gap. Empirically ~8-9 reads of (DSP bufferSize * numBuffers) samples.
        // SAMPLE_RATE (48000 = 1s) is a safe minimum for any DSP configuration.
        private static readonly int MIN_PREFILL_SAMPLES = AudioDecoder.SAMPLE_RATE;

        private bool _loggedReady;
        public override bool IsReady {
            get {
                if (_audioDecoder == null) return true;
                int pcm = _audioDecoder.PCMCount;
                bool eof = _audioDecoder.IsEOF;
                bool ready = pcm >= MIN_PREFILL_SAMPLES || eof;
                if (ready && !_loggedReady) {
                    _loggedReady = true;
                    Debug.Log($"[SYNC] AudioReplay.IsReady=true, pcm={pcm}, eof={eof}, t={Time.realtimeSinceStartup:F4}");
                }
                return ready;
            }
        }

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
                PlayAudioRecording(target.fileName, target.durationInSeconds, relativeSeek);
            } else {
                PlayAudioRecording(metadata.audioRecordings[0].fileName, metadata.audioRecordings[0].durationInSeconds, 0);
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
            if (_seekCoroutine != null) {
                StopCoroutine(_seekCoroutine);
                _seekCoroutine = null;
            }
            _clip = null;
            _audioDecoder?.Dispose();
            _audioDecoder = null;
            _targetAudioFileName = null;
        }

        public void PlayAudioRecording(string fileName, float durationInSeconds, float seekTime) {
            if (string.IsNullOrEmpty(fileName)) return;

            StopReplay();
            _targetAudioFileName = fileName;
            _loggedReady = false;

            _audioDecoder = new AudioDecoder(seekTime);
            _expectedDataChunks = 0;
            _receivedDataChunks = 0;

            // Push header chunk if available and subscribe to future chunks
            if (_replayManager?.Reader != null) {
                _expectedDataChunks = CountDataChunks(fileName);

                bool hasHeader = false;
                if (_replayManager.Reader.AudioHeaders.TryGetValue(fileName, out var headerData)) {
                    _audioDecoder.PushChunk(headerData.Buffer, headerData.Length);
                    hasHeader = true;
                    Debug.Log($"[SYNC] AudioReplay: pushed header chunk, {headerData.Length} bytes");
                }

                if (_expectedDataChunks == 0 && hasHeader) {
                    _audioDecoder.MarkComplete();
                }

                _replayManager.Reader.SubscribeToAudioChunks(OnChunkLoaded);
                Debug.Log($"[SYNC] AudioReplay: subscribed, expectedDataChunks={_expectedDataChunks}, hasHeader={hasHeader}, PCM after subscribe={_audioDecoder.PCMCount}");
            }

            _clipDurationInSeconds = durationInSeconds;
            Debug.Log($"[SYNC] AudioReplay: PlayAudioRecording done, file={fileName}, seek={seekTime:F3}, duration={durationInSeconds:F2}, t={Time.realtimeSinceStartup:F4}");
        }

        public override void BeginPlayback() {
            if (_audioDecoder == null || audioSource == null) return;

            // Create the clip here — NOT earlier — so Unity's audio thread cannot
            // call OnAudioRead before we are ready, which would fill the clip's
            // internal ring buffer with silence.
            _audioDecoder.HasStartedPlayback = true;
            _clip = AudioClip.Create(
                "StreamingAudio",
                (int)(_clipDurationInSeconds * AudioDecoder.SAMPLE_RATE),
                AudioDecoder.CHANNELS,
                AudioDecoder.SAMPLE_RATE,
                true,
                _audioDecoder.OnAudioRead
            );
            audioSource.clip = _clip;
            audioSource.loop = false;
            audioSource.Play();
            AudioSettings.GetDSPBufferSize(out int bufLen, out int numBuf);
            Debug.Log($"[SYNC] AudioReplay: BeginPlayback, PCM={_audioDecoder.PCMCount}, isEOF={_audioDecoder.IsEOF}, DSP buffer={bufLen}x{numBuf}, t={Time.realtimeSinceStartup:F4}");
        }

        private void OnChunkLoaded(PlaybackChunkInfo info, StreamingRecordingReader.AudioChunkData data) {
            if (info.AudioFileName == _targetAudioFileName) {
                _audioDecoder?.PushChunk(data.Buffer, data.Length);
                _receivedDataChunks++;
                Debug.Log($"[SYNC] AudioReplay: chunk received #{_receivedDataChunks}/{_expectedDataChunks}, {data.Length} bytes, isHeader={info.IsHeaderChunk}, tlIdx={info.TimelineIndex}, t={Time.realtimeSinceStartup:F4}");
                if (_receivedDataChunks >= _expectedDataChunks) {
                    _audioDecoder?.MarkComplete();
                    Debug.Log($"[SYNC] AudioReplay: all chunks received, marked complete");
                }
            }
        }

        private int CountDataChunks(string fileName) {
            var chunks = _replayManager.Reader.Timeline.Chunks;
            if (chunks == null) {
                return 0;
            }
            int count = 0;
            for (int i = 0; i < chunks.Length; i++) {
                var c = chunks[i];
                if (c.Type == Binary.ChunkType.Audio) {
                    bool match = (c.AudioFileName == fileName);
                    if (match && !c.IsHeaderChunk) {
                        count++;
                    }
                }
            }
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
            PlayAudioRecording(targetRecording.fileName, targetRecording.durationInSeconds, seekIntoRecording);
            if (play) {
                if (_seekCoroutine != null) StopCoroutine(_seekCoroutine);
                _seekCoroutine = StartCoroutine(WaitAndBeginPlayback());
            }
        }

        private System.Collections.IEnumerator WaitAndBeginPlayback() {
            float timeout = 2f;
            while (!IsReady && timeout > 0) {
                timeout -= Time.deltaTime;
                yield return null;
            }
            BeginPlayback();
            _seekCoroutine = null;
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
