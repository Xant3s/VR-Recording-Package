using UnityEngine;
using UnityEngine.InputSystem;
using VRRecorder.Core;

namespace VRRecorder {
    public class RecordManager : MonoBehaviour {
        [SerializeField] private SimpleRecorder recorder;
        [SerializeField] private InputActionProperty recordButton;
        [SerializeField] [Range(1, 144)] private int framesPerSecond = 30;
        private FixedFrameTime fixedFrameTime;
        public bool IsRecording { get; private set; }
        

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
            if(!IsRecording) return;
            fixedFrameTime.Update();
        }

        private void ToggleRecording() {
            IsRecording = !IsRecording;
            if(IsRecording) {
                recorder.StartRecording();
            }
            else {
                recorder.StopRecording();                
            }
        }
    }
}