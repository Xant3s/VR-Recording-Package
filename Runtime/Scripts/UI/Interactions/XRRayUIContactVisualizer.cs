using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

namespace VRRecorder {
    /// <summary>
    /// Shows a reticle sphere at the hit point of the player's XR Ray Interactors.
    /// Finds ray interactors from the hand hierarchy in SceneReferencesManager.
    /// </summary>
    public class XRRayUIContactVisualizer : MonoBehaviour {
        [SerializeField] private GameObject reticleCustomPrefab;
        [SerializeField] private float reticleScale = 0.02f;
        [SerializeField] private Color reticleColor = Color.cyan;
        [SerializeField] private float hitOffset = 0.015f;

        [Tooltip("Tag that identifies UI canvases where the reticle should appear.")]
        [SerializeField] private string targetTag = "ReticleTarget";

        private static readonly int unityGuizTestMode = Shader.PropertyToID("unity_GUIZTestMode");
        private const int RaySortingOrder = 30001;

        private XRRayInteractor leftInteractor;
        private XRRayInteractor rightInteractor;
        private GameObject leftReticle;
        private GameObject rightReticle;
        private bool initialized;

        private void Update() {
            if(!initialized) TryInitialize();
            UpdateReticle(leftInteractor, leftReticle);
            UpdateReticle(rightInteractor, rightReticle);
        }

        private void TryInitialize() {
            var interactors = FindObjectsOfType<XRRayInteractor>();
            if(interactors.Length == 0) return;

            foreach(var interactor in interactors) {
                if(!interactor.enableUIInteraction) continue;
                if(leftInteractor == null) { leftInteractor = interactor; leftReticle = CreateReticle("Left"); }
                else if(rightInteractor == null) { rightInteractor = interactor; rightReticle = CreateReticle("Right"); }

                var lineRenderer = interactor.GetComponentInChildren<LineRenderer>();
                if(lineRenderer != null) lineRenderer.sortingOrder = RaySortingOrder;

                var lineVisual = interactor.GetComponent<XRInteractorLineVisual>();
                if(lineVisual != null) {
                    lineVisual.invalidColorGradient = new Gradient {
                        alphaKeys = new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0f, 1f) }
                    };
                }
            }

            initialized = true;
        }

        private void UpdateReticle(XRRayInteractor interactor, GameObject reticle) {
            if(interactor == null || reticle == null) return;

            if(!interactor.TryGetHitInfo(out var hitPosition, out var hitNormal, out _, out _)) {
                reticle.SetActive(false);
                return;
            }

            GameObject hitObject = null;
            if(interactor.TryGetCurrentUIRaycastResult(out var uiHit) && uiHit.isValid && uiHit.gameObject != null)
                hitObject = uiHit.gameObject;

            if(hitObject == null || !HasTagInParents(hitObject.transform)) {
                reticle.SetActive(false);
                return;
            }

            reticle.SetActive(true);

            // Match the hit target's layer so the reticle is rendered by the same camera.
            if(uiHit.gameObject != null)
                SetLayerRecursive(reticle, uiHit.gameObject.layer);

            if(hitNormal == Vector3.zero)
                hitNormal = -interactor.transform.forward;

            var toHand = (interactor.transform.position - hitPosition).normalized;
            var offset = (Vector3.Dot(hitNormal, toHand) > 0) ? hitNormal : toHand;

            reticle.transform.position = hitPosition + offset * hitOffset;
            reticle.transform.rotation = Quaternion.LookRotation(offset);
        }

        private bool HasTagInParents(Transform t) {
            while(t) {
                if(t.CompareTag(targetTag)) return true;
                t = t.parent;
            }
            return false;
        }

        private GameObject CreateReticle(string label) {
            if(reticleCustomPrefab != null)
                return Instantiate(reticleCustomPrefab, transform);

            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(go.GetComponent<SphereCollider>());
            go.name = $"Reticle_{label}";
            go.transform.SetParent(transform);
            go.transform.localScale = Vector3.one * reticleScale;
            go.SetActive(false);

            var renderer = go.GetComponent<Renderer>();
            var material = new Material(Shader.Find("UI/Default")) {
                color = reticleColor,
                renderQueue = 4000
            };

            const int compareFunctionAlways = 8;
            material.SetInt(unityGuizTestMode, compareFunctionAlways);
            renderer.material = material;
            renderer.sortingOrder = 30000;

            return go;
        }

        private static void SetLayerRecursive(GameObject go, int layer) {
            go.layer = layer;
            foreach(Transform child in go.transform)
                child.gameObject.layer = layer;
        }

        private void OnDestroy() {
            if(leftReticle != null) Destroy(leftReticle);
            if(rightReticle != null) Destroy(rightReticle);
        }
    }
}