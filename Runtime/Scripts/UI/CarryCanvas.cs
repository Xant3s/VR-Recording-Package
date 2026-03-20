using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VRRecorder.Utils {
    public class CarryCanvas : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler,
        IPointerUpHandler {
        [SerializeField] private Image image;
        [SerializeField] private Color normalColor;
        [SerializeField] private Color highlightColor;
        [SerializeField] private float zoomSpeed = 2.0f;
        [SerializeField] private float minDistance = 0.2f;
        [SerializeField] private float maxDistance = 5.0f;
        [SerializeField] private bool useBounds;
        [SerializeField] private BoxCollider boundsCollider;
        private Transform initialParent;
        private Transform leftHandTarget;
        private Transform rightHandTarget;
        private bool allowPickup;
        private VRCanvas vrCanvas;
        private GameObject activeTeleportInteractor;

        public bool IsCarried { get; private set; }

        public bool AllowPickup {
            get => allowPickup;
            set {
                allowPickup = value;
                if(!value) image.color = normalColor;
            }
        }


        private void Awake() {
            vrCanvas = GetComponentInParent<VRCanvas>();
            var leftHand = SceneReferencesManager.Instance.leftHand;
            var rightHand = SceneReferencesManager.Instance.rightHand;

            initialParent = transform.parent;
            leftHandTarget = new GameObject("Left Hand Carry Canvas").AddComponent<Canvas>().transform;
            rightHandTarget = new GameObject("Right Hand Carry Canvas").AddComponent<Canvas>().transform;
            if(leftHand) leftHandTarget.SetParent(leftHand);
            if(rightHand) rightHandTarget.SetParent(rightHand);
        }

        private void Update() {
            if(!IsCarried) return;

            var input = Core.GlobalInputManager.Instance.GetAdjustDistanceValue();
            if(Mathf.Abs(input) > 0.01f) {
                var pos = transform.localPosition;
                pos.z += input * zoomSpeed * Time.deltaTime;
                pos.z = Mathf.Clamp(pos.z, minDistance, maxDistance);
                transform.localPosition = pos;
            }

            if(useBounds && boundsCollider) {
                var pos = transform.position;
                var b = boundsCollider.bounds;
                pos.x = Mathf.Clamp(pos.x, b.min.x, b.max.x);
                pos.y = Mathf.Clamp(pos.y, b.min.y, b.max.y);
                pos.z = Mathf.Clamp(pos.z, b.min.z, b.max.z);
                transform.position = pos;
            }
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
            transform.localPosition = new Vector3(0, 0, vrCanvas ? vrCanvas.distance : 0.5f);
            
            var rightHand = SceneReferencesManager.Instance.rightHand;
            if(rightHand) {
                foreach(Transform child in rightHand) {
                    if(child.name.Contains("Teleport")) {
                        activeTeleportInteractor = child.gameObject;
                        activeTeleportInteractor.SetActive(false);
                        break;
                    }
                }
            }

            IsCarried = true;
        }

        public void OnPointerUp(PointerEventData eventData) {
            if(!allowPickup) return;
            
            if(vrCanvas) {
                vrCanvas.distance = transform.localPosition.z;
            }

            transform.SetParent(initialParent);
            IsCarried = false;

            if(activeTeleportInteractor) {
                activeTeleportInteractor.SetActive(true);
                activeTeleportInteractor = null;
            }
        }
    }
}