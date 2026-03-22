using System;
using System.Linq;
using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.Core;

namespace VRRecorder.AudioRecording {
    /// <summary>
    /// Encapsulates streaming audio decode + playback via a Unity AudioSource.
    /// Shared by AudioReplay (primary audio) and voiceoverReplay (voiceover audio).
    /// </summary>
    public class StreamingAudioPlayback : IDisposable {
        private readonly AudioSource audioSource;
        private AudioDecoder decoder;
        private AudioClip clip;
        private StreamingRecordingReader reader;
        private Func<PlaybackChunkInfo, bool> chunkFilter;
        private int expectedDataChunks;
        private int receivedDataChunks;
        private float clipDuration;
        private float startTimestampThreshold;
        private float lastPushedTimestamp;

        public bool IsReady => decoder == null || decoder.PCMCount >= decoder.SampleRate || decoder.IsEof;
        public bool IsSetUp => decoder != null;
        public int UnderrunCount => decoder?.UnderrunCount ?? 0;
        internal int ReceivedChunks => receivedDataChunks;
        internal int ExpectedChunks => expectedDataChunks;
        internal float ClipDuration => clipDuration;

        public StreamingAudioPlayback(AudioSource audioSource) {
            this.audioSource = audioSource;
        }

        public void Setup(StreamingRecordingReader reader, string headerKey, float duration, float seekTime, int sampleRate, Func<PlaybackChunkInfo, bool> chunkFilter) {
            Stop();
            this.reader = reader;
            this.chunkFilter = chunkFilter;
            clipDuration = Math.Max(0f, duration - seekTime);

            startTimestampThreshold = CalculateStartThreshold(seekTime);
            var skipTime = Math.Max(0f, seekTime - startTimestampThreshold);

            expectedDataChunks = 0;
            receivedDataChunks = 0;
            lastPushedTimestamp = -1f;

            if(reader != null && !string.IsNullOrEmpty(headerKey)) {
                // If we are seeking past the first chunk, the decoder still needs the headers from Chunk 0.
                // But Chunk 0 also contains audio data (0s to X.Xs) which we must skip.
                if(startTimestampThreshold > 0) {
                    var headerDuration = GetHeaderAudioDuration(headerKey);
                    skipTime += headerDuration;
                }

                var settings = StreamingSettingsProvider.Settings;
                decoder = new AudioDecoder(skipTime, sampleRate, settings.audioPcmBufferSeconds);
                expectedDataChunks = CountDataChunks();

                var hasHeader = false;

                if(reader.AudioHeaders.TryGetValue(headerKey, out var headerData)) {
                    decoder.PushChunk(headerData.buffer, headerData.length);
                    // Match the header chunk in the timeline to get its timestamp for the skip check
                    var headerChunk = reader.Timeline.Chunks.FirstOrDefault(c => c.audioStreamId == headerKey && c.isHeaderChunk);
                    if(headerChunk.audioStreamId != null) {
                        lastPushedTimestamp = headerChunk.startTimestamp;
                        if(IsTargetDataChunk(headerChunk)) receivedDataChunks++;
                    }
                    hasHeader = true;
                }

                if(hasHeader && receivedDataChunks >= expectedDataChunks) {
                    decoder.MarkComplete();
                }

                reader.SubscribeToAudioChunks(OnChunkLoaded);
            }
            else {
                var settings = StreamingSettingsProvider.Settings;
                decoder = new AudioDecoder(skipTime, sampleRate, settings.audioPcmBufferSeconds);
            }
        }

        private float GetHeaderAudioDuration(string streamId) {
            if(reader?.Timeline?.Chunks == null) return 0f;
            var chunks = reader.Timeline.Chunks;
            
            var firstStart = -1f;
            foreach(var chunk in chunks) {
                if(chunk.audioStreamId != streamId || chunk.isHeaderChunk) {
                    if(chunk.audioStreamId == streamId && chunk.isHeaderChunk) firstStart = chunk.startTimestamp;
                    continue;
                }
                
                // This is the first NON-header chunk of this stream
                if(firstStart < 0) return 0f; // Shouldn't happen if isHeaderChunk was set
                return chunk.startTimestamp - firstStart;
            }
            return 0f;
        }

        public void BeginPlayback() {
            if(decoder == null || audioSource == null || audioSource.isPlaying) {
                return;
            }

            decoder.HasStartedPlayback = true;
            clip = AudioClip.Create(
                "StreamingAudio",
                (int)(clipDuration * decoder.SampleRate),
                AudioDecoder.channels,
                decoder.SampleRate,
                true,
                decoder.OnAudioRead
            );
            audioSource.clip = clip;
            audioSource.loop = false;
            audioSource.Play();
        }

        public void Pause() {
            if(audioSource != null && audioSource.isPlaying) {
                audioSource.Pause();
            }
        }

        public void Stop() {
            if(audioSource != null) {
                audioSource.Stop();
                audioSource.clip = null;
            }

            if(reader != null) {
                reader.UnsubscribeFromAudioChunks(OnChunkLoaded);
                reader = null;
            }

            clip = null;
            decoder?.Dispose();
            decoder = null;
            chunkFilter = null;
        }

        public void Dispose() => Stop();

        private void OnChunkLoaded(PlaybackChunkInfo info, StreamingRecordingReader.AudioChunkData data) {
            if(!IsTargetDataChunk(info)) return;

            if(info.startTimestamp <= lastPushedTimestamp) {
                return;
            }

            decoder?.PushChunk(data.buffer, data.length);
            lastPushedTimestamp = info.startTimestamp;
            receivedDataChunks++;
            if(receivedDataChunks >= expectedDataChunks) {
                decoder?.MarkComplete();
            }
        }

        private float CalculateStartThreshold(float seekTime) {
            if(reader?.Timeline?.Chunks == null) return 0f;

            var threshold = 0f;
            foreach(var chunk in reader.Timeline.Chunks) {
                if((chunkFilter == null || chunkFilter(chunk)) && !chunk.isHeaderChunk) {
                    if(chunk.startTimestamp <= seekTime) threshold = chunk.startTimestamp;
                    else break;
                }
            }
            return threshold;
        }

        private bool IsTargetDataChunk(PlaybackChunkInfo info) {
            return (chunkFilter == null || chunkFilter(info)) && 
                   info.startTimestamp >= startTimestampThreshold;
        }

        private int CountDataChunks() {
            var chunks = reader.Timeline.Chunks;
            if(chunks == null) return 0;

            var count = 0;
            foreach(var chunk in chunks) {
                if(IsTargetDataChunk(chunk)) 
                    count++;
            }
            return count;
        }
    }
}
