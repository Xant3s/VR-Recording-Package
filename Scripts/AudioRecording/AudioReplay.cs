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

        public void JumpToTime(float timestamp, MotionData motionData, bool isPlaying) {
            // clear audio playback
            audioSource.Stop();
            audioSource.clip = null;
            
            // check if target timestamp is within the range of audio recordings
            foreach(var audioRecording in motionData.audioRecordings) {
                var startTime = audioRecording.timestamp;
                var endTime = audioRecording.timestamp + audioRecording.durationInSeconds;
                if(timestamp >= startTime && timestamp <= endTime) {
                    // Jump to the correct time in the audio clip
                    var audioClipStartTime = timestamp - startTime;
                    var filePath = Path.Combine(FileUtils.GetRecordingsPath(), audioRecording.fileName);
                    StartCoroutine(LoadAudioClip(filePath, isPlaying, audioClipStartTime));
                    return;
                }
            }
        }

        public bool TryStartPlayingAudio(MotionData motionData, float replayTimestamp, bool startPlaying = true) {
            var audioRecordingToPlay = motionData.audioRecordings.Find(audioRecording => Math.Abs(audioRecording.timestamp - replayTimestamp) < 0.0001f);
            if(audioRecordingToPlay == null) return false;
            var filePath = Path.Combine(FileUtils.GetRecordingsPath(), audioRecordingToPlay.fileName);
            StartCoroutine(LoadAudioClip(filePath, startPlaying));
            return true;
        }

        private IEnumerator LoadAudioClip(string filePath, bool startPlaying, float startTime = 0) {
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
    }
}