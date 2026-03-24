using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VRRecorder.Utils {
    public class HoverEffect : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler {
        [SerializeField] private float increasePercent = 1.5f;
        private Selectable selectable;

        private void Awake() {
            selectable = GetComponent<Selectable>();
        }

        public void OnPointerEnter(PointerEventData eventData) {
            if(selectable != null && !selectable.interactable) return;

            transform.SetAsLastSibling();
            transform.localScale = Vector3.one * increasePercent;
        }

        public void OnPointerExit(PointerEventData eventData) {
            transform.localScale = Vector3.one;
        }
    }
}