using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VRRecorder.Utils {
    public class CarryCanvas : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler,IPointerUpHandler {
        [SerializeField] private Image image;
        [SerializeField] private Color normalColor;
        [SerializeField] private Color highlightColor;
        [SerializeField] private Transform leftHand;
        [SerializeField] private Transform rightHand;
        private Transform initialParent;
        private Transform leftHandTarget;
        private Transform rightHandTarget;
        private bool allowPickup;

        public bool AllowPickup {
            get => allowPickup;
            set {
                allowPickup = value;
                if(!value) image.color = normalColor;
            }
        }


        private void Awake() {
            initialParent = transform.parent;
            leftHandTarget = new GameObject("Left Hand Carry Canvas").AddComponent<Canvas>().transform;
            rightHandTarget = new GameObject("Right Hand Carry Canvas").AddComponent<Canvas>().transform;
            leftHandTarget.SetParent(leftHand);
            rightHandTarget.SetParent(rightHand);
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
        }

        public void OnPointerUp(PointerEventData eventData) {
            if(!allowPickup) return;
            transform.SetParent(initialParent);
        }
    }
}