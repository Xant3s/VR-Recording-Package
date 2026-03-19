using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

namespace VRRecorder.Utils {
    public class ReplayModeManager : MonoBehaviour {
        [SerializeField] private ActionBasedController[] xrInteractionControllers;
        [SerializeField] private GameObject replayUiPanel;
        [SerializeField] private RecordingIconSwitcher recordingIconSwitcher;
        [SerializeField] private AudioSource originalAudioSource;


        public void SetReplayModeEnabled(bool value) {
            SetReplayUiPanelVisible(value);
            SetInteractionsAllowed(!value);
        }

        public void StartRecordBranchingRecording() {
            originalAudioSource.mute = true;
            recordingIconSwitcher.SetIsRecording(true);
            SetInteractionsAllowed(true);
        }

        public void StopRecordBranchingRecording() {
            originalAudioSource.mute = false;
            recordingIconSwitcher.SetIsRecording(false);
            SetInteractionsAllowed(false);
        }

        public void StartRecordVoiceover() {
            originalAudioSource.mute = true;
            recordingIconSwitcher.SetIsRecording(true);
            SetInteractionsAllowed(false);
        }

        public void StopRecordVoiceover() {
            originalAudioSource.mute = false;
            recordingIconSwitcher.SetIsRecording(false);
            SetInteractionsAllowed(false);
        }

        public void SetInteractionsAllowed(bool value) {
            foreach(var controller in xrInteractionControllers) {
                controller.enableInputActions = value;
            }
        }

        public void SetReplayUiPanelVisible(bool isVisible) {
            replayUiPanel.SetActive(isVisible);
        }
    }
}