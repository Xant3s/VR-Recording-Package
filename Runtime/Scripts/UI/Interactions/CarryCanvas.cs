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

        [Header("Bounds")]
        [SerializeField] private bool useBoundsInCarryMode;
        [SerializeField] private BoxCollider boundsCollider;

        [Header("Smoothing (1€ Filter)")]
        [Tooltip("Whether to smooth canvas grab using the 1€ filter.")]
        [SerializeField] private bool smoothCanvasGrab = true;
        [Tooltip("Lower = smoother when still, higher = less lag.")]
        [SerializeField] private float smoothingMinCutoff = 1.5f;
        [Tooltip("Higher = more responsive to fast movement.")]
        [SerializeField] private float smoothingBeta = 1.5f;
        
        private readonly OneEuroFilter oneEuroFilter = new();
        private readonly System.Collections.Generic.List<GameObject> activeTeleportInteractors = new();
        private Transform leftHandTarget;
        private Transform rightHandTarget;
        private VRCanvas vrCanvas;
        private bool allowPickup;
        private bool isPointedAt;
        private Transform carryHand;
        private Vector3 carryLocalOffset;
        private readonly Vector3[] corners = new Vector3[4];
        private Bounds fixedWorldBounds;


        public bool IsCarried { get; private set; }

        public bool UseBounds {
            get => useBoundsInCarryMode;
            set => useBoundsInCarryMode = value;
        }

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

            leftHandTarget = new GameObject("Left Hand Carry Canvas").AddComponent<Canvas>().transform;
            rightHandTarget = new GameObject("Right Hand Carry Canvas").AddComponent<Canvas>().transform;
            if(leftHand) leftHandTarget.SetParent(leftHand);
            if(rightHand) rightHandTarget.SetParent(rightHand);
        }

        private void Start() {
            if(useBoundsInCarryMode && boundsCollider)
                fixedWorldBounds = boundsCollider.bounds;
        }

        private void Update() {
            if(!IsCarried && !isPointedAt) return;

            var input = Core.GlobalInputManager.Instance.GetAdjustDistanceValue();
            if(Mathf.Abs(input) > 0.01f) {
                var delta = input * zoomSpeed * Time.deltaTime;

                if(IsCarried && carryHand) {
                    var mainCam = Camera.main;
                    if(mainCam != null) {
                        var cameraPos = mainCam.transform.position;
                        var theoreticalPos = carryHand.TransformPoint(carryLocalOffset);
                        var dir = (theoreticalPos - cameraPos);
                        dir.y = 0;
                        if(dir == Vector3.zero) dir = mainCam.transform.forward;
                        dir.Normalize();

                        var newPos = theoreticalPos + dir * delta;
                        var currentDist = Vector3.Distance(newPos, cameraPos);
                        var clampedDist = Mathf.Clamp(currentDist, minDistance, maxDistance);

                        var zoomedPos = cameraPos + dir * clampedDist;
                        carryLocalOffset = carryHand.InverseTransformPoint(zoomedPos);

                        if(vrCanvas) vrCanvas.distance = clampedDist;
                    }
                }
                else if(vrCanvas != null) {
                    vrCanvas.AdjustDistance(delta, minDistance, maxDistance);
                }
            }

        }

        private void LateUpdate() {
            if(IsCarried && carryHand) {
                var desiredWorldPos = carryHand.TransformPoint(carryLocalOffset);
                if(useBoundsInCarryMode)
                    desiredWorldPos = ClampToBounds(desiredWorldPos);
                if(smoothCanvasGrab) {
                    oneEuroFilter.UpdateParams(smoothingMinCutoff, smoothingBeta);
                    desiredWorldPos = oneEuroFilter.Filter(desiredWorldPos, Time.unscaledTime);
                }
                transform.position = desiredWorldPos;
                carryLocalOffset = carryHand.InverseTransformPoint(transform.position);
            }
            else if(useBoundsInCarryMode) {
                var target = ClampToBounds(transform.position);
                var mainCam = Camera.main;
                if(mainCam != null) {
                    var camPos = mainCam.transform.position;
                    var dist = Vector3.Distance(target, camPos);
                    if(dist < minDistance) {
                        var dir = (target - camPos);
                        if(dir == Vector3.zero) dir = mainCam.transform.forward;
                        target = camPos + dir.normalized * minDistance;
                    }
                }
                transform.position = Vector3.Lerp(transform.position, target, 10f * Time.deltaTime);
            }
        }

        private Vector3 ClampToBounds(Vector3 worldPos) {
            var lower = fixedWorldBounds.min;
            var upper = fixedWorldBounds.max;

            var rt = transform as RectTransform;
            if(rt != null) {
                rt.GetWorldCorners(corners);
                var minOff = Vector3.one * float.MaxValue;
                var maxOff = Vector3.one * float.MinValue;
                foreach(var corner in corners) {
                    var offset = corner - worldPos;
                    minOff = Vector3.Min(minOff, offset);
                    maxOff = Vector3.Max(maxOff, offset);
                }
                lower -= minOff;
                upper -= maxOff;
            }

            worldPos.x = lower.x <= upper.x ? Mathf.Clamp(worldPos.x, lower.x, upper.x) : (lower.x + upper.x) * 0.5f;
            worldPos.y = lower.y <= upper.y ? Mathf.Clamp(worldPos.y, lower.y, upper.y) : (lower.y + upper.y) * 0.5f;
            worldPos.z = lower.z <= upper.z ? Mathf.Clamp(worldPos.z, lower.z, upper.z) : (lower.z + upper.z) * 0.5f;
            return worldPos;
        }

        private void SetTeleportEnabled(bool value) {
            if(!value) {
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

            carryHand = rightHandTarget;
            carryLocalOffset = carryHand.InverseTransformPoint(transform.position);
            oneEuroFilter.Reset();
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

            carryHand = null;
            IsCarried = false;

            if(!isPointedAt) SetTeleportEnabled(true);
        }
        
        private void OnDisable() {
            isPointedAt = false;
            IsCarried = false;
            carryHand = null;
            SetTeleportEnabled(true);
        }
    }
}