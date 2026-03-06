using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.XR.Interaction.Toolkit;

namespace VRRecorder.Utils {
    public class ReplayModeManager : MonoBehaviour {
        [FormerlySerializedAs("XRInteractionControllers")] [SerializeField] private ActionBasedController[] xrInteractionControllers;
        [SerializeField] private GameObject replayUiPanel;
        [SerializeField] private RecordingIconSwitcher recordingIconSwitcher;
        [SerializeField] private AudioSource originalAudioSource;


        public void SetReplayModeEnabled(bool value) {
            SetReplayUiPanelVisible(value);
            SetInteractionsAllowed(!value);
        }

        public void StartRecordInsertion() {
            originalAudioSource.mute = true;
            recordingIconSwitcher.SetIsRecording(true);
            SetInteractionsAllowed(true);
        }

        public void StopRecordInsertion() {
            originalAudioSource.mute = false;
            recordingIconSwitcher.SetIsRecording(false);
            SetInteractionsAllowed(false);
        }

        public void StartRecordCommentary() {
            originalAudioSource.mute = true;
            recordingIconSwitcher.SetIsRecording(true);
            SetInteractionsAllowed(false);
        }

        public void StopRecordCommentary() {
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