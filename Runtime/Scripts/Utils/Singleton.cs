using UnityEngine;

namespace VRRecorder.Utils {
    public abstract class Singleton<T> : MonoBehaviour where T : MonoBehaviour {
        private static T instance;

        public static T Instance {
            get {
                if(instance == null) {
                    instance = FindObjectOfType<T>();
                }

                return instance;
            }
        }

        public static bool HasInstance => instance != null;

        protected virtual void Awake() {
            if(instance != null && instance != (this as T)) {
                Destroy(this);
                return;
            }

            instance = this as T;
        }

        protected virtual void OnDestroy() {
            if(instance == this as T) {
                instance = null;
            }
        }
    }
}