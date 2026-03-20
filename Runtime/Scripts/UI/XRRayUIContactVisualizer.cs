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

        [Tooltip("The layers on which the reticle is allowed to appear (e.g., Replay UI).")]
        [SerializeField] private LayerMask targetUILayers = 1 << 30;

        private static readonly int unityGuizTestMode = Shader.PropertyToID("unity_GUIZTestMode");

        private XRRayInteractor leftInteractor;
        private XRRayInteractor rightInteractor;
        private GameObject leftReticle;
        private GameObject rightReticle;
        private bool initialized;
        private float nextLogTime;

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
            }

            initialized = true;
        }

        private void UpdateReticle(XRRayInteractor interactor, GameObject reticle) {
            if(interactor == null || reticle == null) return;

            var hasHit = interactor.TryGetHitInfo(out var hitPosition, out var hitNormal, out _, out _);
            var hasUI = interactor.TryGetCurrentUIRaycastResult(out var uiHit);
            var has3D = interactor.TryGetCurrent3DRaycastHit(out var rayHit);

            if(Time.time > nextLogTime) {
                nextLogTime = Time.time + 2f;
            }

            if(!hasHit) {
                reticle.SetActive(false);
                return;
            }

            var showReticle = false;
            
            if(hasUI && uiHit.isValid && uiHit.gameObject != null)
                showReticle = (targetUILayers.value & (1 << uiHit.gameObject.layer)) != 0;
            else if(has3D && rayHit.collider != null)
                showReticle = (targetUILayers.value & (1 << rayHit.collider.gameObject.layer)) != 0;

            if(!showReticle) {
                reticle.SetActive(false);
                return;
            }

            reticle.SetActive(true);

            // Match the hit target's layer so the reticle is rendered by the same camera.
            if(uiHit.gameObject != null)
                reticle.layer = uiHit.gameObject.layer;

            if(hitNormal == Vector3.zero)
                hitNormal = -interactor.transform.forward;

            var toHand = (interactor.transform.position - hitPosition).normalized;
            var offset = (Vector3.Dot(hitNormal, toHand) > 0) ? hitNormal : toHand;

            reticle.transform.position = hitPosition + offset * hitOffset;
            reticle.transform.rotation = Quaternion.LookRotation(offset);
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

        private void OnDestroy() {
            if(leftReticle != null) Destroy(leftReticle);
            if(rightReticle != null) Destroy(rightReticle);
        }
    }
}