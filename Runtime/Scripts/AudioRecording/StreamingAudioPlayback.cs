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

        public bool IsReady => decoder == null || decoder.PCMCount >= AudioDecoder.sampleRate || decoder.IsEof;

        public StreamingAudioPlayback(AudioSource audioSource) {
            this.audioSource = audioSource;
        }

        public void Setup(StreamingRecordingReader reader, string headerKey, float duration, float seekTime, Func<PlaybackChunkInfo, bool> chunkFilter) {
            Stop();
            this.reader = reader;
            this.chunkFilter = chunkFilter;
            clipDuration = duration;

            startTimestampThreshold = 0f;
            if(reader != null && reader.Timeline != null && reader.Timeline.Chunks != null) {
                var chunks = reader.Timeline.Chunks;
                foreach(var chunkInfo in chunks) {
                    if(chunkFilter(chunkInfo) && !chunkInfo.isHeaderChunk) {
                        if(chunkInfo.startTimestamp <= seekTime) {
                            startTimestampThreshold = chunkInfo.startTimestamp;
                        } else {
                            break;
                        }
                    }
                }
            }

            var skipTime = Math.Max(0f, seekTime - startTimestampThreshold);
            decoder = new AudioDecoder(skipTime);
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
                (int)(clipDuration * AudioDecoder.sampleRate),
                AudioDecoder.channels,
                AudioDecoder.sampleRate,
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
            if(chunkFilter != null && chunkFilter(info)) {
                if(!info.isHeaderChunk && info.startTimestamp >= startTimestampThreshold) {
                    decoder?.PushChunk(data.buffer, data.length);
                    receivedDataChunks++;
                    if(receivedDataChunks >= expectedDataChunks) {
                        decoder?.MarkComplete();
                    }
                }
            }
        }

        private int CountDataChunks() {
            var chunks = reader.Timeline.Chunks;
            if(chunks == null) return 0;

            var count = 0;
            for(var i = 0; i < chunks.Length; i++) {
                if(chunkFilter(chunks[i]) && !chunks[i].isHeaderChunk && chunks[i].startTimestamp >= startTimestampThreshold) {
                    count++;
                }
            }

            return count;
        }
    }
}
