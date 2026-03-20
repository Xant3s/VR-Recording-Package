using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VRRecorder.Utils {
    public class CarryCanvas : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler {
        [SerializeField] private Image image;
        [SerializeField] private Color normalColor;
        [SerializeField] private Color highlightColor;
        [SerializeField] private float zoomSpeed = 2.0f;
        [SerializeField] private float minDistance = 0.2f;
        [SerializeField] private float maxDistance = 5.0f;
        [SerializeField] private bool useBounds;
        [SerializeField] private BoxCollider boundsCollider;
        private readonly System.Collections.Generic.List<GameObject> activeTeleportInteractors = new();
        private Transform initialParent;
        private Transform leftHandTarget;
        private Transform rightHandTarget;
        private VRCanvas vrCanvas;
        private bool allowPickup;
        private bool isPointedAt;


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
            if(!IsCarried && !isPointedAt) return;

            var input = Core.GlobalInputManager.Instance.GetAdjustDistanceValue();
            if(Mathf.Abs(input) > 0.01f) {
                var delta = input * zoomSpeed * Time.deltaTime;

                if(IsCarried) {
                    var mainCam = Camera.main;
                    if(mainCam != null) {
                        var cameraPos = mainCam.transform.position;
                        var dir = (transform.position - cameraPos);
                        dir.y = 0;
                        if(dir == Vector3.zero) dir = mainCam.transform.forward;
                        dir.Normalize();

                        var newPos = transform.position + dir * delta;
                        var currentDist = Vector3.Distance(newPos, cameraPos);
                        var clampedDist = Mathf.Clamp(currentDist, minDistance, maxDistance);

                        transform.position = cameraPos + dir * clampedDist;
                        if(vrCanvas) vrCanvas.distance = clampedDist;
                    }
                }
                else if(vrCanvas != null) {
                    vrCanvas.AdjustDistance(delta, minDistance, maxDistance);
                }
            }

            if(IsCarried && useBounds && boundsCollider) {
                var pos = transform.position;
                var b = boundsCollider.bounds;
                pos.x = Mathf.Clamp(pos.x, b.min.x, b.max.x);
                pos.y = Mathf.Clamp(pos.y, b.min.y, b.max.y);
                pos.z = Mathf.Clamp(pos.z, b.min.z, b.max.z);
                transform.position = pos;
            }
        }

        private void SetTeleportEnabled(bool enabled) {
            if(!enabled) {
                DisableTeleportOnHand(SceneReferencesManager.Instance.leftHand);
                DisableTeleportOnHand(SceneReferencesManager.Instance.rightHand);
            }
            else {
                foreach(var obj in activeTeleportInteractors) {
                    if(obj != null) obj.SetActive(true);
                }

                activeTeleportInteractors.Clear();
            }
        }

        private void DisableTeleportOnHand(Transform hand) {
            if(hand == null) return;
            foreach(Transform child in hand) {
                if(child.name.Contains("Teleport") && child.gameObject.activeSelf) {
                    child.gameObject.SetActive(false);
                    activeTeleportInteractors.Add(child.gameObject);
                }
            }
        }

        public void OnPointerEnter(PointerEventData eventData) {
            isPointedAt = true;
            SetTeleportEnabled(false);
            if(!allowPickup) return;
            image.color = highlightColor;
        }

        public void OnPointerExit(PointerEventData eventData) {
            isPointedAt = false;
            if(!IsCarried) SetTeleportEnabled(true);
            if(!allowPickup) return;
            image.color = normalColor;
        }

        public void OnPointerDown(PointerEventData eventData) {
            if(!allowPickup) return;

            transform.SetParent(rightHandTarget, true);
            IsCarried = true;
        }

        public void OnPointerUp(PointerEventData eventData) {
            if(!allowPickup) return;

            if(vrCanvas) {
                var mainCam = Camera.main;
                if(mainCam != null) {
                    vrCanvas.distance = Vector3.Distance(transform.position, mainCam.transform.position);
                }
            }

            transform.SetParent(initialParent, true);
            IsCarried = false;

            if(!isPointedAt) SetTeleportEnabled(true);
        }
    }
}