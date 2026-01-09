using System;
using System.Collections;
using System.IO;
using Core;
using UnityEngine;
using UnityEngine.Networking;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.AudioRecording {
    [RequireComponent(typeof(AudioSource))]
    public class AudioReplay : Player {
        [SerializeField] private AudioSource audioSource;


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
            var url = "file:///" + filePath;
            using (var www = UnityWebRequestMultimedia.GetAudioClip(url, AudioType.WAV)) {
                yield return www.SendWebRequest();
                if (www.result == UnityWebRequest.Result.Success) {
                    var clip = DownloadHandlerAudioClip.GetContent(www);
                    audioSource.clip = clip;
                    audioSource.time = startTime;
                    audioSource.Play();
                    if(!startPlaying) audioSource.Pause();
                }
                else {
                    Debug.LogError("Error loading audio clip: " + www.error);
                }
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