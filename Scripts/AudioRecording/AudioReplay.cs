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

        private string targetAudioFileName;
        private AudioClip clip;
        private AudioDecoder audioDecoder;
        private ReplayManager replayManager;
        private int expectedDataChunks;
        private int receivedDataChunks;
        private float clipDurationInSeconds;
        private Coroutine seekCoroutine;

        // Unity's AudioClip.Create with stream=true synchronously pre-fills an internal ring
        // buffer by calling OnAudioRead multiple times. We must have enough decoded PCM to
        // satisfy this pre-fill, otherwise silence gets baked into the buffer causing an
        // audible gap. Empirically ~8-9 reads of (DSP bufferSize * numBuffers) samples.
        // SAMPLE_RATE (48000 = 1s) is a safe minimum for any DSP configuration.
        private static readonly int minPrefillSamples = AudioDecoder.sampleRate;

        public override bool IsReady {
            get {
                if(audioDecoder == null) return true;
                var pcm = audioDecoder.PCMCount;
                var eof = audioDecoder.IsEof;
                return pcm >= minPrefillSamples || eof;
            }
        }

        private void Awake() {
            if(audioSource == null) {
                audioSource = GetComponent<AudioSource>();
            }

            replayManager = FindObjectOfType<ReplayManager>();
        }

        public override void EvaluateNextKeyframe(Metadata metadata, int frameIndex) {
            // AudioReplay currently relies on continuous streaming + Unity AudioClip internally, 
            // so we generally do not need to seek per frame unless the user actually jumps.
            // If the time gets wildly out of sync, we could theoretically seek, but realistically
            // the AudioSource keeps its own time.
        }

        public override void StartReplay(Metadata metadata) {
            var replayTime = replayManager != null ? replayManager.ReplayTimeInSeconds : 0f;
            if(metadata?.audioRecordings == null || metadata.audioRecordings.Count == 0) return;

            Core.AudioRecording target = null;
            foreach(var r in metadata.audioRecordings) {
                if(replayTime >= r.timestamp && replayTime < r.timestamp + r.durationInSeconds) {
                    target = r;
                    break;
                }
            }

            if(target != null) {
                var relativeSeek = replayTime - target.timestamp;
                PlayAudioRecording(target.fileName, target.durationInSeconds, relativeSeek);
            }
            else {
                PlayAudioRecording(metadata.audioRecordings[0].fileName, metadata.audioRecordings[0].durationInSeconds, 0);
            }
        }

        public override void Pause() {
            if(audioSource != null && audioSource.isPlaying) {
                audioSource.Pause();
            }
        }

        public void SetMuted(bool muted) {
            if(audioSource != null) {
                audioSource.mute = muted;
            }
        }

        public override void StopReplay() {
            if(audioSource != null) {
                audioSource.Stop();
                audioSource.clip = null;
            }

            if(replayManager?.Reader != null) {
                replayManager.Reader.UnsubscribeFromAudioChunks(OnChunkLoaded);
            }

            if(seekCoroutine != null) {
                StopCoroutine(seekCoroutine);
                seekCoroutine = null;
            }

            clip = null;
            audioDecoder?.Dispose();
            audioDecoder = null;
            targetAudioFileName = null;
        }

        public void PlayAudioRecording(string fileName, float durationInSeconds, float seekTime) {
            if(string.IsNullOrEmpty(fileName)) return;

            StopReplay();
            targetAudioFileName = fileName;

            audioDecoder = new AudioDecoder(seekTime);
            expectedDataChunks = 0;
            receivedDataChunks = 0;

            // Push header chunk if available and subscribe to future chunks
            if(replayManager?.Reader != null) {
                expectedDataChunks = CountDataChunks(fileName);

                var hasHeader = false;
                if(replayManager.Reader.AudioHeaders.TryGetValue(fileName, out var headerData)) {
                    audioDecoder.PushChunk(headerData.buffer, headerData.length);
                    hasHeader = true;
                }

                if(expectedDataChunks == 0 && hasHeader) {
                    audioDecoder.MarkComplete();
                }

                replayManager.Reader.SubscribeToAudioChunks(OnChunkLoaded);
            }

            clipDurationInSeconds = durationInSeconds;
        }

        public override void BeginPlayback() {
            if(audioDecoder == null || audioSource == null) return;

            // Create the clip here — NOT earlier — so Unity's audio thread cannot
            // call OnAudioRead before we are ready, which would fill the clip's
            // internal ring buffer with silence.
            audioDecoder.HasStartedPlayback = true;
            clip = AudioClip.Create(
                "StreamingAudio",
                (int)(clipDurationInSeconds * AudioDecoder.sampleRate),
                AudioDecoder.channels,
                AudioDecoder.sampleRate,
                true,
                audioDecoder.OnAudioRead
            );
            audioSource.clip = clip;
            audioSource.loop = false;
            audioSource.Play();
            AudioSettings.GetDSPBufferSize(out var bufLen, out var numBuf);
        }

        private void OnChunkLoaded(PlaybackChunkInfo info, StreamingRecordingReader.AudioChunkData data) {
            if(info.audioFileName == targetAudioFileName) {
                audioDecoder?.PushChunk(data.buffer, data.length);
                receivedDataChunks++;
                if(receivedDataChunks >= expectedDataChunks) {
                    audioDecoder?.MarkComplete();
                }
            }
        }

        private int CountDataChunks(string fileName) {
            var chunks = replayManager.Reader.Timeline.Chunks;
            if(chunks == null) {
                return 0;
            }

            var count = 0;
            for(var i = 0; i < chunks.Length; i++) {
                var c = chunks[i];
                if(c.type == ChunkType.Audio) {
                    var match = (c.audioFileName == fileName);
                    if(match && !c.isHeaderChunk) {
                        count++;
                    }
                }
            }

            return count;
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
                StopReplay();
                return;
            }

            var seekIntoRecording = timeInSeconds - targetRecording.timestamp;
            PlayAudioRecording(targetRecording.fileName, targetRecording.durationInSeconds, seekIntoRecording);
            if(play) {
                if(seekCoroutine != null) StopCoroutine(seekCoroutine);
                seekCoroutine = StartCoroutine(WaitAndBeginPlayback());
            }
        }

        private System.Collections.IEnumerator WaitAndBeginPlayback() {
            var timeout = 2f;
            while(!IsReady && timeout > 0) {
                timeout -= Time.deltaTime;
                yield return null;
            }

            BeginPlayback();
            seekCoroutine = null;
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeJumping,
            Func<int, Core.Frame?> getFrame) {
            var metadata = replayManager?.GetMetadata();
            if(metadata == null) return;
            var targetTime = MetadataUtils.GetTimestampForIndex(metadata, targetFrameIndex);
            JumpToTime(targetTime, metadata, GlobalStateMachine.Instance.IsPlaying);
        }

        private void OnDestroy() {
            StopReplay();
        }
    }
}