using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR.Interaction.Toolkit;
using TMPro;

namespace VRRecorder.UI {
    /// <summary>
    /// Component that closes a TMP_Dropdown when clicking outside it.
    /// </summary>
    [RequireComponent(typeof(TMP_Dropdown))]
    public class DropdownClickOutsideCloser : MonoBehaviour {
        private TMP_Dropdown dropdown;
        private XRRayInteractor[] cachedInteractors;

        private void Awake() {
            dropdown = GetComponent<TMP_Dropdown>();
        }

        private void Start() {
            cachedInteractors = FindObjectsOfType<XRRayInteractor>();
        }

        private void Update() {
            if(!dropdown.IsExpanded) return;

            foreach(var interactor in cachedInteractors) {
                if(interactor == null || !interactor.gameObject.activeInHierarchy) continue;

                // Detect click using XR controller interaction state
                var controller = interactor.GetComponentInParent<XRBaseController>();
                if(controller != null && controller.selectInteractionState.activatedThisFrame) {
                    if(interactor.TryGetCurrentUIRaycastResult(out var hit) && hit.isValid) {
                        if(!IsTargetDropdownOrList(hit.gameObject)) {
                            dropdown.Hide();
                            return;
                        }
                    } else {
                        // Clicked into empty space
                        dropdown.Hide();
                        return;
                    }
                }
            }
        }

        private bool IsTargetDropdownOrList(GameObject hitObject) {
            if(hitObject == null) return false;

            // Check if hit object is child of dropdown
            if(IsChildOf(hitObject.transform, transform)) return true;

            // Check if hit object is child of "Dropdown List"
            var dropdownList = transform.Find("Dropdown List");
            if(dropdownList != null && IsChildOf(hitObject.transform, dropdownList)) return true;

            // Fallback: search for active "Dropdown List" in scene
            var listGO = GameObject.Find("Dropdown List");
            if(listGO != null && listGO.activeInHierarchy && IsChildOf(hitObject.transform, listGO.transform)) return true;

            return false;
        }

        private static bool IsChildOf(Transform child, Transform parent) {
            if(child == null || parent == null) return false;
            var current = child;
            while(current != null) {
                if(current == parent) return true;
                current = current.parent;
            }
            return false;
        }
    }
}