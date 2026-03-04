using Core;
using UnityEngine;
using UnityEngine.InputSystem;
using VRRecorder.Core;

namespace VRRecorder.GestureRecording {
    public class GestureRecorder : Recorder {
        [SerializeField] private Transform leftHand;
        [SerializeField] private Transform rightHand;
        [SerializeField] private InputActionProperty leftPinchAction;
        [SerializeField] private InputActionProperty rightPinchAction;
        [SerializeField] private InputActionProperty leftFistAction;
        [SerializeField] private InputActionProperty rightFistAction;
        
        
        private void Start() {
            leftPinchAction.action.Enable();
            rightPinchAction.action.Enable();
            leftFistAction.action.Enable();
            rightFistAction.action.Enable();
        }

        public override void RecordFrame(Metadata metadata, ref VRRecorder.Core.Frame frame, float timestamp) {
            if(leftHand) {
                frame.leftHand = new HandData {
                    position = leftHand.position,
                    rotation = leftHand.rotation,
                    animationName = GetHandState(leftPinchAction, leftFistAction)
                };
            }     
            if(rightHand) {
                frame.rightHand = new HandData {
                    position = rightHand.position,
                    rotation = rightHand.rotation,
                    animationName = GetHandState(rightPinchAction, rightFistAction)
                };
            }
        }
        
        private string GetHandState(InputActionProperty pinchAction, InputActionProperty fistAction) {
            if(pinchAction.action.IsPressed())
                return "pinch";
            if(fistAction.action.IsPressed())
                return "fist";
            return "open";
        }
    }
}