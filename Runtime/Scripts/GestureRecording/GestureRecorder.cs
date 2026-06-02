using UnityEngine;
using UnityEngine.InputSystem;
using VRRecorder.Core;
using VRRecorder.Utils;
using AnimationType = VRRecorder.Binary.AnimationType;

namespace VRRecorder.GestureRecording {
    public class GestureRecorder : Recorder {
        [SerializeField] private InputActionProperty leftPinchAction;
        [SerializeField] private InputActionProperty rightPinchAction;
        [SerializeField] private InputActionProperty leftFistAction;
        [SerializeField] private InputActionProperty rightFistAction;

        private Transform leftHand;
        private Transform rightHand;
        private HandData? lastLeftHandData;
        private HandData? lastRightHandData;
        private const float positionThreshold = 0.001f;
        private const float positionThresholdSq = positionThreshold * positionThreshold;
        private const float rotationThreshold = 0.01f;

        private void Awake() {
            leftHand = SceneReferencesManager.Instance.leftHand;
            rightHand = SceneReferencesManager.Instance.rightHand;
        }

        private void Start() {
            leftPinchAction.action.Enable();
            rightPinchAction.action.Enable();
            leftFistAction.action.Enable();
            rightFistAction.action.Enable();
        }

        public override void StartRecording(Metadata metadata) {
            lastLeftHandData = null;
            lastRightHandData = null;
        }

        public override void RecordFrame(Metadata metadata, ref Frame frame, float timestamp) {
            if(leftHand) {
                var currentLeft = new HandData {
                    position = leftHand.position,
                    rotation = leftHand.rotation,
                    animation = GetHandState(leftPinchAction, leftFistAction)
                };

                var shouldRecord = frame.isKeyframe || lastLeftHandData == null;
                if(!shouldRecord) {
                    var last = lastLeftHandData.Value;
                    if((currentLeft.position - last.position).sqrMagnitude > positionThresholdSq ||
                       Quaternion.Angle(currentLeft.rotation, last.rotation) > rotationThreshold ||
                       currentLeft.animation != last.animation) {
                        shouldRecord = true;
                    }
                }

                if(shouldRecord) {
                    frame.leftHand = currentLeft;
                    lastLeftHandData = currentLeft;
                }
            }

            if(rightHand) {
                var currentRight = new HandData {
                    position = rightHand.position,
                    rotation = rightHand.rotation,
                    animation = GetHandState(rightPinchAction, rightFistAction)
                };

                var shouldRecord = frame.isKeyframe || lastRightHandData == null;
                if(!shouldRecord) {
                    var last = lastRightHandData.Value;
                    if((currentRight.position - last.position).sqrMagnitude > positionThresholdSq ||
                       Quaternion.Angle(currentRight.rotation, last.rotation) > rotationThreshold ||
                       currentRight.animation != last.animation) {
                        shouldRecord = true;
                    }
                }

                if(shouldRecord) {
                    frame.rightHand = currentRight;
                    lastRightHandData = currentRight;
                }
            }
        }

        private static AnimationType GetHandState(InputActionProperty pinchAction, InputActionProperty fistAction) {
            if(pinchAction.action.IsPressed())
                return AnimationType.Pinch;
            if(fistAction.action.IsPressed())
                return AnimationType.Fist;
            return AnimationType.Open;
        }
    }
}