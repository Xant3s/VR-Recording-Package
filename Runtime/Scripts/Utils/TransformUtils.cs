using UnityEngine;

namespace VRRecorder.Utils {
    public static class TransformUtils {
        public static Transform GetLastChild(this Transform transform) {
            return transform.GetChild(transform.childCount - 1);
        }
    }
}