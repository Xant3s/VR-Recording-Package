using System;
using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.Core;

namespace VRRecorder.AudioRecording {
    /// <summary>
    /// Encapsulates streaming audio decode + playback via a Unity AudioSource.
    /// Shared by AudioReplay (primary audio) and CommentaryReplay (commentary audio).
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

        public bool IsReady => decoder == null || decoder.PCMCount >= decoder.SampleRate || decoder.IsEof;
        public int UnderrunCount => decoder?.UnderrunCount ?? 0;

        public StreamingAudioPlayback(AudioSource audioSource) {
            this.audioSource = audioSource;
        }

        public void Setup(StreamingRecordingReader reader, string headerKey, float duration, float seekTime, Func<PlaybackChunkInfo, bool> chunkFilter) {
            Stop();
            this.reader = reader;
            this.chunkFilter = chunkFilter;
            clipDuration = duration;

            startTimestampThreshold = CalculateStartThreshold(seekTime);

            var skipTime = Math.Max(0f, seekTime - startTimestampThreshold);
            var settings = StreamingSettings.Instance;
            decoder = new AudioDecoder(skipTime, settings.audioSampleRate, settings.audioPcmBufferSeconds);
            expectedDataChunks = 0;
            receivedDataChunks = 0;

            if(reader != null) {
                expectedDataChunks = CountDataChunks();

                var hasHeader = false;
                if(!string.IsNullOrEmpty(headerKey) &&
                   reader.AudioHeaders.TryGetValue(headerKey, out var headerData)) {
                    decoder.PushChunk(headerData.buffer, headerData.length);
                    hasHeader = true;
                }

                if(expectedDataChunks == 0 && hasHeader) {
                    decoder.MarkComplete();
                }

                reader.SubscribeToAudioChunks(OnChunkLoaded);
            }
        }

        public void BeginPlayback() {
            if(decoder == null || audioSource == null || audioSource.isPlaying) return;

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
            
            decoder?.PushChunk(data.buffer, data.length);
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
                   !info.isHeaderChunk && 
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
