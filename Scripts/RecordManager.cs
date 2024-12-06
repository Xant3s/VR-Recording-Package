using UnityEngine;
using UnityEngine.InputSystem;

namespace VRRecorder {
    public class RecordManager : MonoBehaviour {
        [SerializeField] private UnityAnimationRecorder recorder;
        [SerializeField] private InputActionProperty recordButton;
        private bool isRecording;
        

        private void Start() {
            recordButton.action.Enable();
            recordButton.action.performed += _ => ToggleRecording();
        }

        private void ToggleRecording() {
            isRecording = !isRecording;
            if(isRecording) {
                recorder.StartRecording();
            }
            else {
                recorder.StopRecording();                
            }
        }
    }
}