using UnityEngine;
using UnityEngine.InputSystem;

namespace VRRecorder {
    public class RecordManager : MonoBehaviour {
        [SerializeField] private Recorder recorder;
        [SerializeField] private InputActionProperty recordButton;
        [SerializeField] [Range(1, 144)] private int framesPerSecond = 30;
        private float fixedTimeStep;
        private float frameTimeAccumulator;
        private bool isRecording;
        

        private void Awake() {
            fixedTimeStep = 1.0f / framesPerSecond;
        }
        
        private void Start() {
            recordButton.action.Enable();
            recordButton.action.performed += _ => ToggleRecording();
        }

        private void Update() {
            if(!isRecording) return;
            frameTimeAccumulator += Time.deltaTime;

            if(frameTimeAccumulator >= fixedTimeStep) {
                // Fixed-FPS logic
                recorder.RecordFrame();
                frameTimeAccumulator -= fixedTimeStep;
            }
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