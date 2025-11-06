using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace VRRecorder.Core {
    public class GlobalInputManager : MonoBehaviour {
        [SerializeField] private InputActionProperty recordButton;
        [SerializeField] private InputActionProperty toggleAudioRecordingButton;


        private void Awake() {
            recordButton.action.Enable();
            toggleAudioRecordingButton.action.Enable();

            recordButton.action.performed += _ => GlobalStateMachine.Instance.UserWantsToToggleRecording();
            toggleAudioRecordingButton.action.performed += _ => GlobalStateMachine.Instance.UserWantsToToggleRecordingAudio();
        }
    }
}