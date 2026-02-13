using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Core;
using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.Core;
using VRRecorder.Utils;
using Concentus.Structs;
using Concentus.Oggfile;

namespace VRRecorder.AudioRecording {
    [RequireComponent(typeof(AudioSource))]
    public class AudioReplay : Player {
        [SerializeField] private AudioSource audioSource;

        private const int OpusSampleRate = 48000;
        private const int OpusChannels = 1; // Mono for voice recordings

        private StreamingRecordingReader reader;
        private string currentPlayingFile;


        public void SetReader(StreamingRecordingReader newReader) {
            reader = newReader;
        }

        public override void StartReplay(MotionData motionData) {
            Resume();
            TryStartPlayingAudio(motionData, motionData.firstFrameTimestamp);
        }

        public override void Pause() {
            audioSource.Pause();
        }
        
        public void Resume() {
            audioSource.UnPause();
        }

        public void Mute() {
            audioSource.mute = true;
        }
        
        public void Unmute() {
            audioSource.mute = false;       
        }
        
        public override void StopReplay() {
            audioSource.Stop();
            audioSource.clip = null;
            currentPlayingFile = null;
        }
        
        public override void PlayNextKeyframe(MotionData motionData, int currentFrameIndex) {
            var timestamp = MotionDataUtils.GetTimestampForIndex(motionData, currentFrameIndex);
            TryStartPlayingAudio(motionData, timestamp);
        }

        public override void JumpToKeyframeAtIndex(MotionData motionData, int targetFrameIndex, int frameIndexBeforeJumping) {
            var timestamp = MotionDataUtils.GetTimestampForIndex(motionData, targetFrameIndex);
            JumpToTime(timestamp, motionData, GlobalStateMachine.Instance.IsPlaying);
        }

        public void JumpToTime(float timestamp, MotionData motionData, bool isPlaying) {
            StopReplay();
            var audioRecording = TryGetAudioRecordingForTimestamp(motionData, timestamp);

            if(audioRecording != null) {
                EnsureAudioDataLoaded(audioRecording);
                var audioClipStartTime = timestamp - audioRecording.timestamp;
                var filePath = Path.Combine(FileUtils.GetRecordingsPath(), audioRecording.fileName);
                StartCoroutine(LoadAudioClip(filePath, audioRecording.data, isPlaying, audioClipStartTime));
            }
        }

        public void TryStartPlayingAudio(MotionData motionData, float replayTimestamp, bool startPlaying = true) {
            // Use range check instead of strict equality to robustly find audio
            var audioRecordingToPlay = TryGetAudioRecordingForTimestamp(motionData, replayTimestamp);

            if(audioRecordingToPlay == null) {
                return;
            }

            // Don't restart if already playing the same file
            if (currentPlayingFile == audioRecordingToPlay.fileName && audioSource.isPlaying) {
                return;
            }

            // Lazy-load audio data from reader if not yet loaded
            EnsureAudioDataLoaded(audioRecordingToPlay);

            Debug.Log($"[AudioReplay] Starting playback: {audioRecordingToPlay.fileName} at {replayTimestamp:F4}");

            // Calculate correct offset (e.g. if we start at 0.016s but audio starts at 0s)
            var startTimeOffset = replayTimestamp - audioRecordingToPlay.timestamp;
            var filePath = Path.Combine(FileUtils.GetRecordingsPath(), audioRecordingToPlay.fileName);
            StartCoroutine(LoadAudioClip(filePath, audioRecordingToPlay.data, startPlaying, startTimeOffset));
        }

        protected internal IEnumerator LoadAudioClip(string filePath, byte[] audioData, bool startPlaying, float startTime = 0) {
            AudioClip clip = null;
            Exception loadError = null;
            
            try {
                if(audioData != null && audioData.Length > 0) {
                    clip = LoadOpusFromMemory(audioData, filePath);
                }
                else {
                    Debug.LogWarning($"No embedded audio data found for {Path.GetFileName(filePath)}. Skipping playback.");
                    yield break;
                }
            }
            catch(Exception e) {
                loadError = e;
            }
            
            yield return null;
            
            if(clip != null) {
                // Ensure we update currentPlayingFile only on success
                currentPlayingFile = Path.GetFileName(filePath);
                
                audioSource.clip = clip;
                audioSource.time = startTime;
                audioSource.Play();
                if(!startPlaying) audioSource.Pause();
            }
            else {
                Debug.LogError($"Error loading audio clip: {loadError?.Message ?? "Unknown error"}");
            }
        }
        
        private AudioClip LoadOpusFromMemory(byte[] data, string debugName) {
            using var memoryStream = new MemoryStream(data);
            return DecodeOpusStream(memoryStream, Path.GetFileNameWithoutExtension(debugName));
        }

        private AudioClip DecodeOpusStream(Stream stream, string clipName) {
            var opusDecoder = new OpusDecoder(OpusSampleRate, OpusChannels);
            var oggReader = new OpusOggReadStream(opusDecoder, stream);
                
            var allSamples = new List<float>();
                
            while(oggReader.HasNextPacket) {
                var samples = oggReader.DecodeNextPacket();
                if(samples != null && samples.Length > 0) {
                    // Convert short samples to float
                    foreach(var sample in samples) {
                        allSamples.Add(sample / (float)short.MaxValue);
                    }
                }
            }
                
            if(allSamples.Count == 0) {
                throw new InvalidDataException("No audio samples decoded from Opus stream");
            }
                
            var totalSamplesPerChannel = allSamples.Count / OpusChannels;
            var audioClip = AudioClip.Create(
                clipName,
                totalSamplesPerChannel,
                OpusChannels,
                OpusSampleRate,
                false
            );
                
            audioClip.SetData(allSamples.ToArray(), 0);
            return audioClip;
        }
        
        private void EnsureAudioDataLoaded(Core.AudioRecording audioRecording) {
            if(audioRecording.data == null && reader != null) {
                audioRecording.data = reader.ReadAudioData(audioRecording.fileName);
            }
        }

        protected Core.AudioRecording TryGetAudioRecordingForTimestamp(MotionData motionData, float timestamp) {
            foreach(var audioRecording in motionData.audioRecordings) {
                var startTime = audioRecording.timestamp;
                var endTime = audioRecording.timestamp + audioRecording.durationInSeconds;
                if(timestamp >= startTime && timestamp <= endTime) {
                    return audioRecording;
                }
            }
            
            return null;
        }
    }
}