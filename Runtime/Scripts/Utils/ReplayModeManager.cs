using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

namespace VRRecorder.Utils {
    public class ReplayModeManager : MonoBehaviour {
        [SerializeField] private GameObject replayUiPanel;
        [SerializeField] private RecordingIconSwitcher recordingIconSwitcher;
        [SerializeField] private AudioSource originalAudioSource;
        [SerializeField] private Material recordingAnnotationMaterial;
        private Material originalHandMaterial;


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

        public static bool IsAnyObjectBeingInteracted() {
            var refs = SceneReferencesManager.Instance;
            if(!refs || refs.xrObjectInteractionControllers == null) return false;
            foreach(var controller in refs.xrObjectInteractionControllers) {
                var interactor = controller.GetComponent<XRBaseInteractor>();
                if(interactor && interactor.hasSelection) return true;
            }
            return false;
        }

        public static void SetInteractionsAllowed(bool value) {
            foreach(var controller in SceneReferencesManager.Instance.xrObjectInteractionControllers) {
                controller.enableInputActions = value;
            }
        }


        private void SetHandsOrange(bool isOrange) {
            Transform[] hands = { SceneReferencesManager.Instance.leftHand, SceneReferencesManager.Instance.rightHand };
            foreach(var hand in hands) {
                var renderers = hand.GetComponentsInChildren<Renderer>();
                foreach(var r in renderers) {
                    if(r is LineRenderer) continue;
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