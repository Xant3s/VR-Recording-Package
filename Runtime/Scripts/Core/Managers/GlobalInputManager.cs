using UnityEngine;
using UnityEngine.InputSystem;

namespace VRRecorder.Core {
    public class GlobalInputManager : MonoBehaviour {
        [SerializeField] private InputActionProperty recordButton;
        [SerializeField] private InputActionProperty toggleAudioRecordingButton;
        [SerializeField] private InputActionProperty toggleReplayModeButton;


        private void Awake() {
            recordButton.action.Enable();
            toggleAudioRecordingButton.action.Enable();
            toggleReplayModeButton.action.Enable();

            recordButton.action.performed += async _ => await GlobalStateMachine.Instance.UserWantsToToggleRecordingAsync();
            toggleAudioRecordingButton.action.performed += async _ => await GlobalStateMachine.Instance.UserWantsToToggleRecordingAudioAsync();
            toggleReplayModeButton.action.performed += _ => GlobalStateMachine.Instance.UserWantsToToggleReplayUI();
        }

        private void OnDisable() {
            recordButton.action.Disable();
            toggleAudioRecordingButton.action.Disable();
            toggleReplayModeButton.action.Disable();
        }
    }
}