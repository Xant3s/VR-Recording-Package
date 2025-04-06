using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using VRRecorder.SimpleRecording;
using VRRecorder.Utils;

namespace VRRecorder.AudioRecording {
    [RequireComponent(typeof(AudioSource))]
    public class AudioReplay : MonoBehaviour {
        private AudioSource audioSource;


        private void Awake() {
            audioSource = GetComponent<AudioSource>();
        }

        public void Pause() {
            audioSource.Pause();
        }
        
        public void Resume() {
            audioSource.UnPause();
        }

        public void JumpToTime(float timestamp, MotionData motionData) {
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
                    StartCoroutine(LoadAudioClip(filePath, audioClipStartTime));
                    audioSource.Pause();
                    return;
                }
            }
        }

        public void TryStartPlayingAudio(MotionData motionData, float replayTimestamp) {
            var audioRecordingToPlay = motionData.audioRecordings.Find(audioRecording => Math.Abs(audioRecording.timestamp - replayTimestamp) < 0.0001f);
            if(audioRecordingToPlay == null) return;
            var filePath = Path.Combine(FileUtils.GetRecordingsPath(), audioRecordingToPlay.fileName);
            StartCoroutine(LoadAudioClip(filePath));
        }

        private IEnumerator LoadAudioClip(string filePath, float startTime = 0) {
            var url = "file:///" + filePath;
            using (var www = UnityWebRequestMultimedia.GetAudioClip(url, AudioType.WAV)) {
                yield return www.SendWebRequest();
                if (www.result == UnityWebRequest.Result.Success) {
                    var clip = DownloadHandlerAudioClip.GetContent(www);
                    audioSource.clip = clip;
                    audioSource.time = startTime;
                    audioSource.Play();
                }
                else {
                    Debug.LogError("Error loading audio clip: " + www.error);
                }
            }
        }
    }
}