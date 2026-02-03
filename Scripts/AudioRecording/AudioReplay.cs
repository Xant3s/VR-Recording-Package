using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Core;
using UnityEngine;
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
                var audioClipStartTime = timestamp - audioRecording.timestamp;
                var filePath = Path.Combine(FileUtils.GetRecordingsPath(), audioRecording.fileName);
                StartCoroutine(LoadAudioClip(filePath, isPlaying, audioClipStartTime));
            }
        }

        public void TryStartPlayingAudio(MotionData motionData, float replayTimestamp, bool startPlaying = true) {
            var audioRecordingToPlay = motionData.audioRecordings.Find(audioRecording => Math.Abs(audioRecording.timestamp - replayTimestamp) < 0.0001f);
            if(audioRecordingToPlay == null) return;
            var filePath = Path.Combine(FileUtils.GetRecordingsPath(), audioRecordingToPlay.fileName);
            StartCoroutine(LoadAudioClip(filePath, startPlaying));
        }

        protected internal IEnumerator LoadAudioClip(string filePath, bool startPlaying, float startTime = 0) {
            AudioClip clip = null;
            Exception loadError = null;
            
            try {
                clip = LoadOpusFile(filePath);
            }
            catch(Exception e) {
                loadError = e;
            }
            
            yield return null;
            
            if(clip != null) {
                audioSource.clip = clip;
                audioSource.time = startTime;
                audioSource.Play();
                if(!startPlaying) audioSource.Pause();
            }
            else {
                Debug.LogError($"Error loading audio clip: {loadError?.Message ?? "Unknown error"}");
            }
        }
        
        private AudioClip LoadOpusFile(string filePath) {
            if(!File.Exists(filePath)) {
                throw new FileNotFoundException($"Audio file not found: {filePath}");
            }

            using var fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read);
            var opusDecoder = new OpusDecoder(OpusSampleRate, OpusChannels);
            var oggReader = new OpusOggReadStream(opusDecoder, fileStream);
                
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
                throw new InvalidDataException("No audio samples decoded from Opus file");
            }
                
            var totalSamplesPerChannel = allSamples.Count / OpusChannels;
            var audioClip = AudioClip.Create(
                Path.GetFileNameWithoutExtension(filePath),
                totalSamplesPerChannel,
                OpusChannels,
                OpusSampleRate,
                false
            );
                
            audioClip.SetData(allSamples.ToArray(), 0);
            return audioClip;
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