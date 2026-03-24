using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

namespace VRRecorder.Utils {
    [DisallowMultipleComponent]
    public class SceneReferencesManager : Singleton<SceneReferencesManager> {
        [Tooltip("The savegame manager for the host project.")] 
        [SerializeField] public SavegameManagerAdapter savegameManager;

        [Tooltip("The left hand transform of the VR player.")] 
        [SerializeField] public Transform leftHand;

        [Tooltip("The right hand transform of the VR player.")]
        [SerializeField] public Transform rightHand;

        [Tooltip("Interaction controllers that are used for interacting with objects.")]
        [SerializeField] public ActionBasedController[] xrObjectInteractionControllers;

        [Tooltip("Interaction controllers that are used for UI interaction.")]
        [SerializeField] public ActionBasedController[] xrUIInteractionControllers;
    }
}