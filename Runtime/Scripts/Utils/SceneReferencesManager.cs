using UnityEngine;

namespace VRRecorder.Utils {
    [DisallowMultipleComponent]
    public class SceneReferencesManager : MonoBehaviour {
        [Tooltip("The savegame manager for the host project.")] [SerializeField]
        public SavegameManagerAdapter savegameManager;

        [Tooltip("The left hand transform of the VR player.")] [SerializeField]
        public Transform leftHand;

        [Tooltip("The right hand transform of the VR player.")] [SerializeField]
        public Transform rightHand;


        public static SceneReferencesManager Instance { get; private set; }


        private void Awake() {
            if(Instance != null && Instance != this) {
                Destroy(gameObject);
                return;
            }

            Instance = this;
        }

        private void OnDestroy() {
            if(Instance == this) Instance = null;
        }
    }
}