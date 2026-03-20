using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VRRecorder.Core;

namespace VRRecorder.Utils {
    public class CarryCanvas : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler,
        IPointerUpHandler {
        [SerializeField] private Image image;
        [SerializeField] private Color normalColor;
        [SerializeField] private Color highlightColor;
        private Transform initialParent;
        private Transform leftHandTarget;
        private Transform rightHandTarget;
        private bool allowPickup;

        public bool IsCarried { get; private set; }

        public bool AllowPickup {
            get => allowPickup;
            set {
                allowPickup = value;
                if(!value) image.color = normalColor;
            }
        }


        private void Awake() {
            var leftHand = SceneReferencesManager.Instance.leftHand;
            var rightHand = SceneReferencesManager.Instance.rightHand;

            initialParent = transform.parent;
            leftHandTarget = new GameObject("Left Hand Carry Canvas").AddComponent<Canvas>().transform;
            rightHandTarget = new GameObject("Right Hand Carry Canvas").AddComponent<Canvas>().transform;
            if(leftHand) leftHandTarget.SetParent(leftHand);
            if(rightHand) rightHandTarget.SetParent(rightHand);
        }

        public void OnPointerEnter(PointerEventData eventData) {
            if(!allowPickup) return;
            image.color = highlightColor;
        }

        public void OnPointerExit(PointerEventData eventData) {
            if(!allowPickup) return;
            image.color = normalColor;
        }

        public void OnPointerDown(PointerEventData eventData) {
            if(!allowPickup) return;
            transform.SetParent(rightHandTarget);
            IsCarried = true;
        }

        public void OnPointerUp(PointerEventData eventData) {
            if(!allowPickup) return;
            transform.SetParent(initialParent);
            IsCarried = false;
        }
    }
}