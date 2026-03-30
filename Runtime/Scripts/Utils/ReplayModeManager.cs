using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using VRRecorder.Core;

namespace VRRecorder.Utils {
    public class ReplayModeManager : MonoBehaviour {
        [SerializeField] private GameObject replayUiPanel;
        [SerializeField] private RecordingIconSwitcher recordingIconSwitcher;
        [SerializeField] private AudioSource originalAudioSource;
        [SerializeField] private Material recordingAnnotationMaterial;
        private Material originalHandMaterial;


        private void OnEnable() {
            GlobalStateMachine.Instance.onEnableReplayMode.AddListener(DisableHandColliders);
            GlobalStateMachine.Instance.onDisableReplayMode.AddListener(EnableHandColliders);
        }

        private void OnDisable() {
            if(GlobalStateMachine.HasInstance) {
                GlobalStateMachine.Instance.onEnableReplayMode.RemoveListener(DisableHandColliders);
                GlobalStateMachine.Instance.onDisableReplayMode.RemoveListener(EnableHandColliders);
            }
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


        private static void DisableHandColliders() => SetHandCollidersEnabled(false);
        private static void EnableHandColliders()  => SetHandCollidersEnabled(true);

        private static void SetHandCollidersEnabled(bool value) {
            Transform[] hands = { SceneReferencesManager.Instance.leftHand, SceneReferencesManager.Instance.rightHand };
            foreach(var hand in hands)
                foreach(var c in hand.GetComponentsInChildren<Collider>())
                    c.enabled = value;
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