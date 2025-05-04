using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;

namespace VRRecorder.Utils {
    public class PointerUpHandler : MonoBehaviour, IPointerUpHandler {
        public UnityEvent onPointerUp;
        
        public void OnPointerUp(PointerEventData eventData) {
            onPointerUp?.Invoke();
        }
    }
}