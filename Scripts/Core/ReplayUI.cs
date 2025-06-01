using System;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Insertion;
using VRRecorder.Utils;

namespace VRRecorder {
    public class ReplayUI: MonoBehaviour {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private InsertionReplay insertionReplay;
        [SerializeField] private GameObject noClipInfoBox;
        [SerializeField] private GameObject replayControls;
        [SerializeField] private Button nextButton;
        [SerializeField] private Button previousButton;
        [SerializeField] private Button deleteButton;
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
        public Button commentaryOverlapPromptKeepExistingButton;
        public Button commentaryOverlapPromptDeleteExistingButton;
        

        private void Start() {
            replayManager.OnReplayStart.AddListener(UpdateUIPlaying);
            replayManager.OnReplayPaused.AddListener(UpdateUIPaused);
            replayManager.OnReplayFinished.AddListener(UpdateUIFinished);
            replayManager.OnJumpToTime.AddListener(UpdatePlayIcon);
            insertionReplay?.OnReplayStart.AddListener(UpdateUIPlaying);
            insertionReplay?.OnReplayPaused.AddListener(UpdateUIPaused);
            insertionReplay?.OnReplayFinished.AddListener(UpdateUIFinished);
            insertionReplay?.OnJumpToTime.AddListener(UpdatePlayIcon);
            
            UpdatePlayIcon();
            timeText.text = "00:00:000";
            
            PopulateReplayClipDropdown();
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
                replayManager.LoadMotionDataFromRecFile($"{recordingsFolderPath}/{clipName}.rec");
                timeText.text = "00:00:000";
                timeSlider.value = 0;
            });
            
            var hasInitialReplayClip = replayManager.HasInitialReplayClip();
            noClipInfoBox.SetActive(!hasInitialReplayClip);
            replayControls.SetActive(hasInitialReplayClip);
            
            replayManager.OnSelectionChanged.AddListener(() => {
                var insertion = replayManager.Selection?.GetComponent<Insertion.Insertion>();
                timeSlider.transform.GetLastChild().gameObject.SetActive(!insertion);
            });
        }

        private void UpdatePlayIcon() {
            playButtonImage.sprite = replayManager.IsPlaying ? pauseIcon : playIcon;
        }

        public void PopulateReplayClipDropdown() {
            replayClipDropdown.ClearOptions();
            replayClipDropdown.options.Add(new TMP_Dropdown.OptionData("Select recording..."));
            replayClipDropdown.AddOptions(ReplayManager.GetReplayClipNames());
        }

        public void SelectLatestRecording() {
            replayClipDropdown.value = replayClipDropdown.options.Count - 1;
        }

        public void UnselectRecording() {
            replayClipDropdown.value = 0;
        }
        
        public void SetCommentaryOverlapDialogVisibility(bool value) {
            replayClipDropdown.transform.parent.gameObject.SetActive(!value);
            replayControls.SetActive(!value);
            commentaryOverlapPromptKeepExistingButton.transform.parent.gameObject.SetActive(value);
        }

        private void UpdateUIPlaying() {
            replayClipDropdown.enabled = false;
            selectRecordingText.text = "Playing:";
            playButtonImage.sprite = pauseIcon;
        }

        private void UpdateUIPaused() {
            replayClipDropdown.enabled = true;
            selectRecordingText.text = "Select recording:";
            playButtonImage.sprite = playIcon;
        }

        private void UpdateUIFinished() {
            replayClipDropdown.enabled = true;
            selectRecordingText.text = "Select recording:";
            playButtonImage.sprite = replayIcon;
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

        public void PlayNextClip() {
            var currentIndex = replayClipDropdown.value;
            if(currentIndex <= replayClipDropdown.options.Count - 1) {
                replayClipDropdown.value = currentIndex + 1;
            }
        }

        public void PlayPreviousClip() {
            var currentIndex = replayClipDropdown.value;
            if(currentIndex > 1) {
                replayClipDropdown.value = currentIndex - 1;
            }
        }

        public void JumpToNextAnnotation() {
            replayManager.JumpToNextAnnotation();
            timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
        }
        
        public void JumpToPreviousAnnotation() {
            replayManager.JumpToPreviousAnnotation();
            timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
        }
    }
}