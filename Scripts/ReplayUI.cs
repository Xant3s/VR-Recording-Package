using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRRecorder {
    public class ReplayUI: MonoBehaviour {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private Slider timeSlider;
        [SerializeField] private TMP_Text playButtonText;
        [SerializeField] private TMP_Text timeText;


        private void Start() {
            replayManager.OnReplayStart.AddListener(() => {
                timeSlider.interactable = false;
                timeSlider.onValueChanged.RemoveAllListeners();
            });
            
            replayManager.OnReplayPaused.AddListener(() => {
                timeSlider.interactable = true;
                timeSlider.onValueChanged.AddListener(value =>replayManager.NormalizedStartTime = value);
            });
            
            replayManager.OnReplayFinished.AddListener(() => {
                timeSlider.interactable = true;
                timeSlider.onValueChanged.AddListener(value =>replayManager.NormalizedStartTime = value);
                playButtonText.text = "Play";
            });
            
            timeSlider.onValueChanged.AddListener(value =>replayManager.NormalizedStartTime = value);
            playButtonText.text = replayManager.IsPlaying ? "Pause" : "Play";
            timeText.text = "00:00:000";
        }

        private void Update() {
            if(replayManager.IsPlaying) {
                timeSlider.value = replayManager.NormalizedAnimationTime;
                var timeSpan = TimeSpan.FromSeconds(replayManager.AnimationTime);
                timeText.text = $"{timeSpan.Minutes:D2}:{timeSpan.Seconds:D2}:{timeSpan.Milliseconds:D3}";
            }
        }
        
        public void TogglePlayState() {
            playButtonText.text = replayManager.IsPlaying ? "Pause" : "Play";
        }
    }
}