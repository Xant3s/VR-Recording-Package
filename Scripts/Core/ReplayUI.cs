using System;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using VRRecorder.Bookmarks;
using VRRecorder.Commentary;
using VRRecorder.Core;
using VRRecorder.Insertion;
using VRRecorder.Utils;

namespace VRRecorder {
    public class ReplayUI: MonoBehaviour {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private BookmarkReplay bookmarkReplay;
        [SerializeField] private CommentaryUI commentaryUI;
        [SerializeField] private InsertionUI insertionUI;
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
        
        [HideInInspector] public UnityEvent OnSelectionChanged = new();
        public Slider timeSlider;
        public bool updateTimeSlider = true;    // When an insertion is replayed, the time slider (which represents the original clip) should not be updated automatically.
        
        public GameObject Selection {
            get => selection;
            set {
                selection = value;
                var insertion = selection?.GetComponent<Insertion.Insertion>();
                timeSlider.transform.GetLastChild().gameObject.SetActive(!insertion);
                OnSelectionChanged?.Invoke();
            }
        }
        
        private GameObject selection;
        
        

        private void Start() {
            replayManager.OnReplayStart.AddListener(UpdateUIPlaying);
            replayManager.OnReplayPaused.AddListener(UpdateUIPaused);
            replayManager.OnReplayFinished.AddListener(UpdateUIFinished);
            replayManager.OnJumpToTime.AddListener(UpdatePlayIcon);
            replayManager.OnJumpToTime.AddListener(UpdateTimeLabel);
            
            UpdatePlayIcon();
            timeText.text = "00:00:000";
            
            PopulateReplayClipDropdown();
            replayClipDropdown.onValueChanged.AddListener(ChangeReplayClip);
            
            timeSlider.onValueChanged.AddListener(val => {
                if(!GlobalStateMachine.Instance.IsInsertionLoaded)
                    replayManager.JumpToTime(val);
            });
            timeSlider?.GetComponent<PointerUpHandler>()?.onPointerUp.AddListener(() => {
                if(GlobalStateMachine.Instance.IsInsertionLoaded)
                    GlobalStateMachine.Instance.UserWantsToStopPlayingInsertion();
            });
        }

        private void ChangeReplayClip(int index) {
            if(index == 0) {
                noClipInfoBox.SetActive(true);
                replayControls.SetActive(false);
                replayManager.SetMotionData(null, null);
                GlobalStateMachine.Instance.UserChangedLoadedClip();
                return;
            } 
            
            noClipInfoBox.SetActive(false);
            replayControls.SetActive(true);
            timeText.text = "00:00:000";
            timeSlider.value = 0;
            
            var recordingsFolderPath = FileUtils.GetRecordingsPath();
            var clipName = replayClipDropdown.options[index].text;
            var (data, filePath, reader) = FileUtils.LoadRecording(clipName);
            if(data == null) return;
            replayManager.SetMotionData(data, filePath, reader);
            PopulateTimeline(data);
            GlobalStateMachine.Instance.UserChangedLoadedClip();
        }

        private void UpdatePlayIcon() {
            playButtonImage.sprite = GlobalStateMachine.Instance.IsPlaying ? pauseIcon : playIcon;
        }
        
        private void UpdateTimeLabel() {
            var timeSpan = TimeSpan.FromSeconds(replayManager.ReplayTimeInSeconds);
            timeText.text = $"{timeSpan.Minutes:D2}:{timeSpan.Seconds:D2}:{timeSpan.Milliseconds:D3}";
        }

        public void PopulateReplayClipDropdown() {
            replayClipDropdown.ClearOptions();
            replayClipDropdown.options.Add(new TMP_Dropdown.OptionData("Select recording..."));
            var replayClipNames = FileUtils.GetReplayClipNames();
            replayClipNames.Reverse();
            replayClipDropdown.AddOptions(replayClipNames);
        }

        public void PopulateTimeline(MotionData data) {
            bookmarkReplay.ClearBookmarks();
            bookmarkReplay.CreateBookmarks(data);
            commentaryUI.ClearAnnotations();
            commentaryUI.CreateAnnotations(data);
            insertionUI.ClearAnnotations();
            insertionUI.CreateAnnotations(data);
        }
        
        public void DeleteSelection() {
            var commentary = Selection?.GetComponent<VRRecorder.Commentary.Commentary>();
            var insertion = Selection?.GetComponent<Insertion.Insertion>();
            Selection = null;
            if(commentary) commentary.Delete();
            if(insertion) insertion.Delete();
            if(!commentary && !insertion) {
                var filePath = replayManager.GetLoadedFilePath();
                replayManager.SetMotionData(null, null);

                if(!string.IsNullOrEmpty(filePath)) {
                    var binaryPath = filePath.AsBinaryPath();
                    if(File.Exists(binaryPath)) File.Delete(binaryPath);
                }

                UnselectRecording();
                PopulateReplayClipDropdown();
            }
        }

        public void UpdateTimeSlider() {
            timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
        }
        
        private void UnselectRecording() {
            replayClipDropdown.value = 0;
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
            if(GlobalStateMachine.Instance.IsPlaying) {
                if(updateTimeSlider) {
                    UpdateTimeSlider();
                }
                UpdateTimeLabel();
            }
        }

        public void JumpToNextAnnotation() {
            AnnotationHelper.Instance.JumpToNextAnnotation();
            if(updateTimeSlider) {
                timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
            }
        }
        
        public void JumpToPreviousAnnotation() {
            AnnotationHelper.Instance.JumpToPreviousAnnotation();
            if(updateTimeSlider) {
                timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
            }
        }
    }
}