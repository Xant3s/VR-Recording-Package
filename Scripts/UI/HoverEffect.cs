using UnityEngine;
using UnityEngine.EventSystems;

namespace VRRecorder.Utils {
    public class HoverEffect : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler {
        [SerializeField] private float increasePercent = 1.5f;

        public void OnPointerEnter(PointerEventData eventData) {
            transform.SetAsLastSibling();
            transform.localScale = Vector3.one * increasePercent;
        }

        public void OnPointerExit(PointerEventData eventData) {
            transform.localScale = Vector3.one;
        }
    }
}