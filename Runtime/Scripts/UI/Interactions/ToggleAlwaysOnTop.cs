using UnityEngine;
using UnityEngine.UI;

namespace VRRecorder.Utils {
    public class ToggleAlwaysOnTop : MonoBehaviour {
        [SerializeField] private GameObject container;
        [SerializeField] private Button button;
        private bool isAlwaysOnTop;
        private int uiLayerId;
        private int alwaysOnTopLayerId;


        private void Awake() {
            uiLayerId = LayerMask.NameToLayer("UI");
            alwaysOnTopLayerId = LayerMask.NameToLayer("UI always on top");

            if(alwaysOnTopLayerId == -1) {
                Debug.LogError(
                    $"LayerUtils: Layer '{alwaysOnTopLayerId}' not found. Please ensure it exists in Project Settings > Tags and Layers.");
            }

            isAlwaysOnTop = container.layer == alwaysOnTopLayerId;
        }

        public void Toggle() {
            SetAlwaysOnTop(!isAlwaysOnTop);
        }

        public void ForceAlwaysOnTop(bool forced) {
            if(forced) SetAlwaysOnTop(true);
            if(button) button.interactable = !forced;
        }

        private void SetAlwaysOnTop(bool value) {
            isAlwaysOnTop = value;
            var layerId = isAlwaysOnTop ? alwaysOnTopLayerId : uiLayerId;
            var allTransforms = container.GetComponentsInChildren<Transform>(includeInactive: true);
            foreach(var t in allTransforms) {
                t.gameObject.layer = layerId;
            }
        }
    }
}