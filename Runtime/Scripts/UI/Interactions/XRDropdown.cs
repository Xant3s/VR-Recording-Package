using TMPro;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using VRRecorder.Utils;

namespace VRRecorder.UI {
    public class XRDropdown : TMP_Dropdown {
        private bool isExpanded;
        private bool wasExpandedOnPointerDown;
        private XRRayInteractor[] rayInteractors;
        private ActionBasedController[] uiControllers;

        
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
        }

        private bool IsClickInsideDropdownList(UnityEngine.EventSystems.PointerEventData eventData) {
            if(eventData.pointerCurrentRaycast.gameObject == null) return false;
            var dropdownList = transform.GetLastChild();
            return dropdownList.name.Equals("Dropdown List")
                && eventData.pointerCurrentRaycast.gameObject.transform.IsChildOf(dropdownList);
        }

        private void OnUIInteraction(InputAction.CallbackContext ctx) {
            if(!isExpanded) return;

            foreach(var interactor in rayInteractors) {
                if(interactor && interactor.TryGetCurrentUIRaycastResult(out var hit) && hit.gameObject) {
                    if(hit.gameObject.transform.IsChildOf(transform))
                        return;

                    var dropdownList = transform.GetLastChild();
                    if(dropdownList.name.Equals("Dropdown List") && hit.gameObject.transform.IsChildOf(dropdownList))
                        return;
                }
            }

            Hide();
            isExpanded = false;
        }
    }
}
