using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace VRRecorder.UI {
    /// <summary>
    /// Attached to a TMP_Dropdown to allow closing it by clicking the dropdown header again.
    /// </summary>
    [RequireComponent(typeof(TMP_Dropdown))]
    public class TMPDropdownToggle : MonoBehaviour, IPointerClickHandler, IPointerDownHandler {
        private TMP_Dropdown dropdown;
        private bool wasExpandedOnPointerDown;

        private void Awake() {
            dropdown = GetComponent<TMP_Dropdown>();
        }

        public void OnPointerDown(PointerEventData eventData) {
            wasExpandedOnPointerDown = dropdown.IsExpanded;
        }

        public void OnPointerClick(PointerEventData eventData) {
            if(wasExpandedOnPointerDown) {
                dropdown.Hide();
            }
        }
    }
}