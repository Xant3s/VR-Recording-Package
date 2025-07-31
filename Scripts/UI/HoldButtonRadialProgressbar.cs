using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace VRRecorder.Utils {
    public class HoldButtonRadialProgressbar : MonoBehaviour {
        [SerializeField] private InputActionProperty inputActionReference;
        [SerializeField] private Slider slider;
        [SerializeField] private float holdTimeThreshold = 1f;
        private bool isHolding;
        private float holdTime;


        private void OnEnable() {
            inputActionReference.action.Enable();
            inputActionReference.action.started += OnButtonPressed;
            inputActionReference.action.canceled += OnButtonReleased;
        }

        private void OnDisable() {
            inputActionReference.action.Disable();
            inputActionReference.action.started -= OnButtonPressed;
            inputActionReference.action.canceled -= OnButtonReleased;
        }

        private void Update() {
            if(isHolding) {
                holdTime += Time.deltaTime;
                var percentage = Mathf.Clamp01(holdTime / holdTimeThreshold);
                slider.value = percentage;

                if(holdTime >= holdTimeThreshold) {
                    OnButtonReleased();
                }
            }
        }

        private void OnButtonPressed(InputAction.CallbackContext context) {
            isHolding = true;
            holdTime = 0f;
            slider.value = 0f;
        }

        private void OnButtonReleased(InputAction.CallbackContext context = default) {
            isHolding = false;
            holdTime = 0f;
            slider.value = 0f;
        }
    }
}