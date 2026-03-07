using UnityEngine;

namespace VRRecorder.Utils {
    public class ToggleAlwaysOnTop : MonoBehaviour {
        [SerializeField] private GameObject container;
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
            isAlwaysOnTop = !isAlwaysOnTop;
            var layerId = isAlwaysOnTop ? alwaysOnTopLayerId : uiLayerId;
            var allTransforms = container.GetComponentsInChildren<Transform>(includeInactive: true);
            foreach(var t in allTransforms) {
                t.gameObject.layer = layerId;
            }
        }
    }
}