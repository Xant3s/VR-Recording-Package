using System;
using System.Collections;
using System.Collections.Generic;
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

        public void TryPlayAudio(MotionData motionData, float replayTimestamp) {
            var audioRecordingToPlay = motionData.audioRecordings.Find(audioRecording => Math.Abs(audioRecording.timestamp - replayTimestamp) < 0.0001f);
            if(audioRecordingToPlay == null) return;
            var filePath = Path.Combine(FileUtils.GetRecordingsPath(), audioRecordingToPlay.fileName);
            StartCoroutine(LoadAudioClip(filePath));
        }

        private IEnumerator LoadAudioClip(string filePath) {
            var url = "file:///" + filePath;
            using (var www = UnityWebRequestMultimedia.GetAudioClip(url, AudioType.WAV)) {
                yield return www.SendWebRequest();
                if (www.result == UnityWebRequest.Result.Success) {
                    var clip = DownloadHandlerAudioClip.GetContent(www);
                    audioSource.clip = clip;
                    audioSource.Play();
                }
                else {
                    Debug.LogError("Error loading audio clip: " + www.error);
                }
            }
        }
    }
}