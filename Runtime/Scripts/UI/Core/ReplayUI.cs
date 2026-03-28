using System;
using System.Collections;
using System.IO;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRRecorder.Bookmarks;
using VRRecorder.Voiceover;
using VRRecorder.Core;
using VRRecorder.BranchingRecording;
using VRRecorder.UI;
using VRRecorder.Utils;

namespace VRRecorder {
    public class ReplayUI : MonoBehaviour {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private BookmarkReplay bookmarkReplay;
        [SerializeField] internal VoiceoverUI voiceoverUI;
        [SerializeField] private BranchingRecordingUI branchingRecordingUI;
        [SerializeField] private GameObject noClipInfoBox;
        [SerializeField] private GameObject replayControls;
        [SerializeField] private Button nextButton;
        [SerializeField] private Button previousButton;
        [SerializeField] private Button deleteButton;
        [SerializeField] private Button recordButton;
        [SerializeField] private DeleteConfirmationDialog deleteConfirmationDialog;
        [SerializeField] private TMP_Dropdown replayClipDropdown;
        [SerializeField] private TMP_Text selectRecordingText;
        [SerializeField] private Image playButtonImage;
        [SerializeField] private Image loopButtonImage;
        [SerializeField] private TMP_Text timeText;
        [SerializeField] private Sprite playIcon;
        [SerializeField] private Sprite pauseIcon;
        [SerializeField] private Sprite replayIcon;
        private GameObject selection;
        private float frozenSliderValue;

        [HideInInspector] public UnityEvent onSelectionChanged = new();
        public Slider timeSlider;
        public bool updateTimeSlider = true; // When a branching recording is replayed, the time slider (which represents the original clip) should not be updated automatically.

        public GameObject Selection {
            get => selection;
            set {
                selection = value;
                var branchingRecording = selection?.GetComponent<BranchingRecording.BranchingRecording>();
                timeSlider.transform.GetLastChild().gameObject.SetActive(!branchingRecording);
                onSelectionChanged?.Invoke();
            }
        }



        private void Start() {
            replayManager.onReplayStart.AddListener(UpdateUIPlaying);
            replayManager.onReplayPaused.AddListener(UpdateUIPaused);
            replayManager.onReplayFinished.AddListener(UpdateUIFinished);
            replayManager.onJumpToTime.AddListener(UpdatePlayIcon);
            replayManager.onJumpToTime.AddListener(UpdateTimeLabel);
            GlobalStateMachine.Instance.OnStateChanged += _ => UpdatePlayIcon();
            replayManager.onMetadataChanged.AddListener(() => {
                if(!GlobalStateMachine.Instance.IsBranchingRecordingLoaded)
                    PopulateTimeline(replayManager.GetMetadata());
            });

            UpdatePlayIcon();
            timeText.text = "00:00:000";

            PopulateReplayClipDropdown();
            replayClipDropdown.onValueChanged.AddListener(ChangeReplayClip);

            timeSlider.onValueChanged.AddListener(val => {
                if(GlobalStateMachine.Instance.IsBranchingRecordingLoaded) {
                    timeSlider.SetValueWithoutNotify(frozenSliderValue);
                    return;
                }
                Selection = null;
                AnnotationHelper.Instance.ClearNavigationState();
                replayManager.JumpToTime(val);
            });
            timeSlider?.GetComponent<PointerUpHandler>()?.onPointerUp.AddListener(() => {
                if(GlobalStateMachine.Instance.IsBranchingRecordingLoaded)
                    GlobalStateMachine.Instance.UserWantsToStopPlayingBranchingRecording();
            });
        }

        private async Task ChangeReplayClipAsync(int index) {
            if(index == 0) {
                noClipInfoBox.SetActive(true);
                replayControls.SetActive(false);
                replayManager.LoadRecording(null, null);
                GlobalStateMachine.Instance.UserChangedLoadedClip();
                return;
            }

            var clipName = replayClipDropdown.options[index].text;
            var (data, filePath, reader) = await FileUtils.LoadRecording(clipName);
            if(data == null) {
                PopulateReplayClipDropdown();
                return;
            }

            noClipInfoBox.SetActive(false);
            replayControls.SetActive(true);
            timeText.text = "00:00:000";
            timeSlider.value = 0;

            replayManager.LoadRecording(data, filePath, reader);
            GlobalStateMachine.Instance.UserChangedLoadedClip();
        }

        public void ChangeReplayClip(int index) {
            ChangeReplayClipAsync(index).RunAsCoroutine(this);
        }

        private void UpdatePlayIcon() {
            var state = GlobalStateMachine.Instance.State;
            if(GlobalStateMachine.Instance.IsPlaying)
                playButtonImage.sprite = pauseIcon;
            else if(state == GlobalState.FinishedBranchingRecording)
                playButtonImage.sprite = replayIcon;
            else
                playButtonImage.sprite = playIcon;
        }

        private void UpdateTimeLabel() {
            if(!updateTimeSlider) return;
            var timeSpan = TimeSpan.FromSeconds(replayManager.ReplayTimeInSeconds);
            timeText.text = $"{timeSpan.Minutes:D2}:{timeSpan.Seconds:D2}:{timeSpan.Milliseconds:D3}";
        }

        public void SetReplayControlsInteractable(bool interactable) {
            nextButton.interactable = interactable;
            previousButton.interactable = interactable;
            deleteButton.interactable = interactable;
            replayClipDropdown.interactable = interactable;
            timeSlider.interactable = interactable;
            playButtonImage.GetComponent<Button>().interactable = interactable;
            loopButtonImage.GetComponent<Button>().interactable = interactable;
        }

        public void SetRecordButtonInteractable(bool interactable) {
            recordButton.interactable = interactable;
        }

        public void PopulateReplayClipDropdown() {
            replayClipDropdown.ClearOptions();
            replayClipDropdown.options.Add(new TMP_Dropdown.OptionData("Select recording..."));
            var sceneName = SceneManager.GetSceneAt(SceneManager.sceneCount - 1).name.Replace(' ', '_');
            var replayClipNames = FileUtils.GetReplayClipNames(sceneName);
            replayClipNames.Reverse();
            replayClipDropdown.AddOptions(replayClipNames);

            var loadedPath = replayManager.GetLoadedFilePath();
            if(!string.IsNullOrEmpty(loadedPath)) {
                var loadedName = Path.GetFileNameWithoutExtension(loadedPath);
                var index = replayClipDropdown.options.FindIndex(o => o.text == loadedName);
                if(index >= 0) replayClipDropdown.SetValueWithoutNotify(index);
            }
        }

        public void SelectClipByPath(string filePath) {
            PopulateReplayClipDropdown();
            var clipName = Path.GetFileNameWithoutExtension(filePath);
            var index = replayClipDropdown.options.FindIndex(o => o.text == clipName);
            if(index >= 0) {
                replayClipDropdown.SetValueWithoutNotify(index);
                ChangeReplayClip(index);
            }
        }

        public void PopulateTimeline(Metadata data) {
            Selection = null;
            bookmarkReplay.ClearBookmarks();
            bookmarkReplay.CreateBookmarks(data);
            voiceoverUI.ClearAnnotations();
            voiceoverUI.CreateAnnotations(data);
            branchingRecordingUI.ClearAnnotations();
            branchingRecordingUI.CreateAnnotations(data);
        }
        
        public void UpdateTimeSlider() {
            var value = replayManager.NormalizedReplayTime;
            frozenSliderValue = value;
            timeSlider.SetValueWithoutNotify(value);
        }

        public void OnDeleteButtonClicked() {
            var sel = Selection;
            if(sel) {
                var voiceover = sel.GetComponent<VRRecorder.Voiceover.Voiceover>();
                var label = voiceover ? "voice-over" : "branching recording";
                deleteConfirmationDialog.SetMessage($"Delete the selected {label}?");
            }
            else {
                var fileName = Path.GetFileNameWithoutExtension(replayManager.GetLoadedFilePath());
                deleteConfirmationDialog.SetMessage($"Delete recording \"{fileName}\"?");
            }
        }

        public void DeleteSelection() {
            StartCoroutine(DeleteSelectionCoroutine());
        }

        private IEnumerator DeleteSelectionCoroutine() {
            yield return DeleteSelectionAsync().AsCoroutine();
        }

        private async Task DeleteSelectionAsync() {
            var selection = Selection;
            if(selection) {
                var voiceover = selection.GetComponent<VRRecorder.Voiceover.Voiceover>();
                var branchingRecording = selection.GetComponent<BranchingRecording.BranchingRecording>();
                Selection = null;
                if(voiceover)
                    await voiceover.DeleteAsync();
                if(branchingRecording)
                    await branchingRecording.DeleteAsync();
                return;
            }

            var filePath = replayManager.GetLoadedFilePath();
            replayManager.JumpToTime(0);
            replayManager.StopPlayers();
            replayManager.LoadRecording(null, null);

            if(!string.IsNullOrEmpty(filePath) && File.Exists(filePath)) {
                File.Delete(filePath);
            }

            UnselectRecording();
            PopulateReplayClipDropdown();
        }

        private void UnselectRecording() {
            replayClipDropdown.value = 0;
        }

        private void UpdateUIPlaying() {
            replayClipDropdown.interactable = false;
            deleteButton.interactable = false;
            selectRecordingText.text = "Playing:";
            playButtonImage.sprite = pauseIcon;
        }

        private void UpdateUIPaused() {
            replayClipDropdown.interactable = true;
            deleteButton.interactable = true;
            selectRecordingText.text = "Select recording:";
            playButtonImage.sprite = playIcon;
        }

        private void UpdateUIFinished() {
            replayClipDropdown.interactable = true;
            deleteButton.interactable = true;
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