using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using VRRecorder.Utils;

namespace VRRecorder.UI {
    public class XRDropdown : TMP_Dropdown {
        private bool isExpanded;
        private bool wasExpandedOnPointerDown;
        private XRRayInteractor[] rayInteractors;
        private ActionBasedController[] uiControllers;
        private Transform activeDropdownList;

        
        protected override void OnEnable() {
            base.OnEnable();
            var refs = SceneReferencesManager.Instance;
            rayInteractors = new[] {
                refs.leftHand.GetComponentInChildren<XRRayInteractor>(),
                refs.rightHand.GetComponentInChildren<XRRayInteractor>()
            };
            uiControllers = refs.xrUIInteractionControllers;
            foreach(var controller in uiControllers) {
                if(controller && controller.uiPressAction.action != null)
                    controller.uiPressAction.action.performed += OnUIInteraction;
            }
        }

        protected override void OnDisable() {
            base.OnDisable();
            if(uiControllers == null) return;
            foreach(var controller in uiControllers) {
                if(controller && controller.uiPressAction.action != null)
                    controller.uiPressAction.action.performed -= OnUIInteraction;
            }
        }

        public override void OnPointerDown(UnityEngine.EventSystems.PointerEventData eventData) {
            base.OnPointerDown(eventData);
            wasExpandedOnPointerDown = IsExpanded;
        }

        public override void OnPointerClick(UnityEngine.EventSystems.PointerEventData eventData) {
            if(wasExpandedOnPointerDown) {
                if(!IsClickInsideDropdownList(eventData)) {
                    Hide();
                    isExpanded = false;
                }
                return;
            }
            base.OnPointerClick(eventData);
            isExpanded = !isExpanded;
            if(isExpanded) CacheDropdownList();
        }

        private void CacheDropdownList() {
            activeDropdownList = null;
            var lastChild = transform.GetLastChild();
            if(lastChild != null && lastChild.name == "Dropdown List") {
                activeDropdownList = lastChild;
                return;
            }
            // Dropdown list may be reparented to root canvas - search upward for canvas and find it
            var canvas = GetComponentInParent<Canvas>()?.rootCanvas;
            if(canvas == null) return;
            foreach(Transform child in canvas.transform) {
                if(child.name == "Dropdown List") {
                    activeDropdownList = child;
                    return;
                }
            }
        }

        private bool IsHitInsideDropdown(GameObject hitObject) {
            if(hitObject == null) return false;
            if(hitObject.transform.IsChildOf(transform)) return true;
            if(activeDropdownList != null && hitObject.transform.IsChildOf(activeDropdownList)) return true;
            return false;
        }

        private bool IsClickInsideDropdownList(UnityEngine.EventSystems.PointerEventData eventData) {
            if(eventData.pointerCurrentRaycast.gameObject == null) return false;
            if(activeDropdownList != null)
                return eventData.pointerCurrentRaycast.gameObject.transform.IsChildOf(activeDropdownList);
            var dropdownList = transform.GetLastChild();
            return dropdownList.name.Equals("Dropdown List")
                && eventData.pointerCurrentRaycast.gameObject.transform.IsChildOf(dropdownList);
        }

        private void OnUIInteraction(InputAction.CallbackContext ctx) {
            if(!isExpanded) return;

            var hitOutside = false;
            foreach(var interactor in rayInteractors) {
                if(interactor && interactor.TryGetCurrentUIRaycastResult(out var hit) && hit.gameObject) {
                    if(IsHitInsideDropdown(hit.gameObject))
                        return;
                    hitOutside = true;
                }
            }

            if(!hitOutside) return;

            Hide();
            isExpanded = false;
            activeDropdownList = null;
        }
    }
}
