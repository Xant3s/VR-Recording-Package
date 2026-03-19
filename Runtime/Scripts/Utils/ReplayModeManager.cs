using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

namespace VRRecorder.Utils {
    public class ReplayModeManager : MonoBehaviour {
        [SerializeField] private GameObject replayUiPanel;
        [SerializeField] private RecordingIconSwitcher recordingIconSwitcher;
        [SerializeField] private AudioSource originalAudioSource;
        [SerializeField] private Material recordingAnnotationMaterial;
        private readonly ActionBasedController[] xrInteractionControllers = new ActionBasedController[2];
        private Material originalHandMaterial;


        private void Awake() {
            xrInteractionControllers[0] = SceneReferencesManager.Instance.leftHand.GetComponent<ActionBasedController>();
            xrInteractionControllers[1] = SceneReferencesManager.Instance.rightHand.GetComponent<ActionBasedController>();
        }

        public void SetReplayModeEnabled(bool value) {
            SetReplayUiPanelVisible(value);
            SetInteractionsAllowed(!value);
        }

        public void StartRecordBranchingRecording() {
            originalAudioSource.mute = true;
            recordingIconSwitcher.SetIsRecording(true);
            SetInteractionsAllowed(true);
            SetHandsOrange(true);
        }

        public void StopRecordBranchingRecording() {
            originalAudioSource.mute = false;
            recordingIconSwitcher.SetIsRecording(false);
            SetInteractionsAllowed(false);
            SetHandsOrange(false);
        }

        public void StartRecordVoiceover() {
            originalAudioSource.mute = true;
            recordingIconSwitcher.SetIsRecording(true);
            SetInteractionsAllowed(false);
            SetHandsOrange(true);
        }

        public void StopRecordVoiceover() {
            originalAudioSource.mute = false;
            recordingIconSwitcher.SetIsRecording(false);
            SetInteractionsAllowed(false);
            SetHandsOrange(false);
        }

        public void SetInteractionsAllowed(bool value) {
            foreach(var controller in xrInteractionControllers) {
                controller.enableInputActions = value;
            }
        }


        private void SetHandsOrange(bool isOrange) {
            foreach(var controller in xrInteractionControllers) {
                var model = controller.model ? controller.model : controller.transform;
                var renderers = model.GetComponentsInChildren<Renderer>();
                foreach(var r in renderers) {
                    if(isOrange) {
                        if(originalHandMaterial == null) originalHandMaterial = r.sharedMaterial;
                        r.sharedMaterial = recordingAnnotationMaterial;
                    }
                    else if(originalHandMaterial != null) {
                        r.sharedMaterial = originalHandMaterial;
                    }
                }
            }
            if(!isOrange) originalHandMaterial = null;
        }

        private void SetReplayUiPanelVisible(bool isVisible) {
            replayUiPanel.SetActive(isVisible);
        }
    }
}