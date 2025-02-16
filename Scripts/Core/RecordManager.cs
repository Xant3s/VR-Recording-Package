using UnityEngine;
using UnityEngine.InputSystem;

namespace VRRecorder {
    public class RecordManager : MonoBehaviour {
        [SerializeField] private Recorder recorder;
        [SerializeField] private InputActionProperty recordButton;
        [SerializeField] [Range(1, 144)] private int framesPerSecond = 30;
        private FixedFrameTime fixedFrameTime;
        private bool isRecording;
        

        private void Awake() {
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(recorder.RecordFrame);
            recorder.framesPerSecond = framesPerSecond;
        }
        
        private void Start() {
            recordButton.action.Enable();
            recordButton.action.performed += _ => ToggleRecording();
        }

        private void Update() {
            if(!isRecording) return;
            fixedFrameTime.Update();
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