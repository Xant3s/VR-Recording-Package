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

        private HandData? lastLeftHand;
        private HandData? lastRightHand;
        private const float positionThreshold = 0.001f;
        private const float rotationThreshold = 0.01f;

        public override void StartRecording(Metadata metadata) {
            lastLeftHand = null;
            lastRightHand = null;
        }

        public override void RecordFrame(Metadata metadata, ref Frame frame, float timestamp) {
            if(leftHand) {
                var currentLeft = new HandData {
                    position = leftHand.position,
                    rotation = leftHand.rotation,
                    animationName = GetHandState(leftPinchAction, leftFistAction)
                };

                var shouldRecord = frame.isKeyframe || lastLeftHand == null;
                if(!shouldRecord) {
                    var last = lastLeftHand.Value;
                    if(Vector3.Distance(currentLeft.position, last.position) > positionThreshold ||
                       Quaternion.Angle(currentLeft.rotation, last.rotation) > rotationThreshold ||
                       currentLeft.animationName != last.animationName) {
                        shouldRecord = true;
                    }
                }

                if(shouldRecord) {
                    frame.leftHand = currentLeft;
                    lastLeftHand = currentLeft;
                }
            }

            if(rightHand) {
                var currentRight = new HandData {
                    position = rightHand.position,
                    rotation = rightHand.rotation,
                    animationName = GetHandState(rightPinchAction, rightFistAction)
                };

                var shouldRecord = frame.isKeyframe || lastRightHand == null;
                if(!shouldRecord) {
                    var last = lastRightHand.Value;
                    if(Vector3.Distance(currentRight.position, last.position) > positionThreshold ||
                       Quaternion.Angle(currentRight.rotation, last.rotation) > rotationThreshold ||
                       currentRight.animationName != last.animationName) {
                        shouldRecord = true;
                    }
                }

                if(shouldRecord) {
                    frame.rightHand = currentRight;
                    lastRightHand = currentRight;
                }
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