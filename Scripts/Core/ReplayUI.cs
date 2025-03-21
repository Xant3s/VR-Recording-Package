using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.SimpleRecording;
using VRRecorder.Utils;

namespace VRRecorder {
    public class ReplayUI: MonoBehaviour {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private GameObject noClipInfoBox;
        [SerializeField] private GameObject replayControls;
        [SerializeField] private Button nextButton;
        [SerializeField] private Button previousButton;
        [SerializeField] private TMP_Dropdown replayClipDropdown;
        [SerializeField] private TMP_Text selectRecordingText;
        [SerializeField] private Image playButtonImage;
        [SerializeField] private Image loopButtonImage;
        [SerializeField] private TMP_Text timeText;
        [SerializeField] private Sprite playIcon;
        [SerializeField] private Sprite pauseIcon;
        [SerializeField] private Sprite replayIcon;
        [SerializeField] private Sprite loopIcon;
        [SerializeField] private Sprite stopLoopIcon;
        
        public Slider timeSlider;

        

        private void Start() {
            replayManager.OnReplayStart.AddListener(() => {
                timeSlider.interactable = false;
                replayClipDropdown.enabled = false;
                nextButton.interactable = false;
                previousButton.interactable = false;
                selectRecordingText.text = "Playing:";
                playButtonImage.sprite = pauseIcon;
                timeSlider.onValueChanged.RemoveAllListeners();
            });
            
            replayManager.OnReplayPaused.AddListener(() => {
                timeSlider.interactable = true;
                replayClipDropdown.enabled = true;
                nextButton.interactable = true;
                previousButton.interactable = true;
                selectRecordingText.text = "Select recording:";
                playButtonImage.sprite = playIcon;
                timeSlider.onValueChanged.AddListener(value =>replayManager.NormalizedStartTime = value);
            });
            
            replayManager.OnReplayFinished.AddListener(() => {
                timeSlider.interactable = true;
                replayClipDropdown.enabled = true;
                nextButton.interactable = true;
                previousButton.interactable = true;
                selectRecordingText.text = "Select recording:";
                playButtonImage.sprite = replayIcon;
                timeSlider.onValueChanged.AddListener(value =>replayManager.NormalizedStartTime = value);
            });
            
            timeSlider.onValueChanged.AddListener(value =>replayManager.NormalizedStartTime = value);
            playButtonImage.sprite = replayManager.IsPlaying ? pauseIcon : playIcon;
            timeText.text = "00:00:000";
            
            replayClipDropdown.ClearOptions();
            replayClipDropdown.options.Add(new TMP_Dropdown.OptionData("Select recording..."));
            replayClipDropdown.AddOptions(ReplayManager.GetReplayClipNames());
            replayClipDropdown.onValueChanged.AddListener(index => {
                if(index == 0) {
                    noClipInfoBox.SetActive(true);
                    replayControls.SetActive(false);
                    return;
                } 
                noClipInfoBox.SetActive(false);
                replayControls.SetActive(true);
                var recordingsFolderPath = FileUtils.GetRecordingsPath();
                var clipName = replayClipDropdown.options[index].text;
                ((SimpleReplay) replayManager).LoadMotionDataFromFile($"{recordingsFolderPath}/{clipName}.json");
                timeText.text = "00:00:000";
                timeSlider.value = 0;
            });
            
            var hasInitialReplayClip = ((SimpleReplay)replayManager).HasInitialReplayClip();
            noClipInfoBox.SetActive(!hasInitialReplayClip);
            replayControls.SetActive(hasInitialReplayClip);
        }

        private void Update() {
            if(replayManager.IsPlaying) {
                timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
                var timeSpan = TimeSpan.FromSeconds(replayManager.ReplayTimeInSeconds);
                timeText.text = $"{timeSpan.Minutes:D2}:{timeSpan.Seconds:D2}:{timeSpan.Milliseconds:D3}";
            }
        }

        public void ToggleRepeatState() {
            loopButtonImage.sprite = replayManager.IsLooping ? stopLoopIcon : loopIcon;
        }

        public void PlayNext() {
            var currentIndex = replayClipDropdown.value;
            if(currentIndex <= replayClipDropdown.options.Count - 1) {
                replayClipDropdown.value = currentIndex + 1;
            }
        }

        public void PlayPrevious() {
            var currentIndex = replayClipDropdown.value;
            if(currentIndex > 1) {
                replayClipDropdown.value = currentIndex - 1;
            }
        }
    }
}