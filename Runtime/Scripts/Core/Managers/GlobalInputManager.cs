using UnityEngine;
using UnityEngine.InputSystem;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class GlobalInputManager : Singleton<GlobalInputManager> {
        [SerializeField] private InputActionProperty recordButton;
        [SerializeField] private InputActionProperty toggleAudioRecordingButton;
        [SerializeField] private InputActionProperty toggleReplayModeButton;
        [SerializeField] private InputActionProperty adjustDistance;


        protected override void Awake() {
            base.Awake();
            recordButton.action.Enable();
            toggleAudioRecordingButton.action.Enable();
            toggleReplayModeButton.action.Enable();
            adjustDistance.action.Enable();

            recordButton.action.performed += _ => GlobalStateMachine.Instance.UserWantsToToggleRecording();
            toggleAudioRecordingButton.action.performed += _ => GlobalStateMachine.Instance.UserWantsToToggleRecordingAudio();
            toggleReplayModeButton.action.performed += _ => GlobalStateMachine.Instance.UserWantsToToggleReplayUI();
        }

        public float GetAdjustDistanceValue() => adjustDistance.action.ReadValue<float>();

        private void OnDisable() {
            recordButton.action.Disable();
            toggleAudioRecordingButton.action.Disable();
            toggleReplayModeButton.action.Disable();
            adjustDistance.action.Disable();
        }
    }
}