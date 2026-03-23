using UnityEngine;

namespace VRRecorder.Utils {
    public static class TransformUtils {
        public static Transform GetLastChild(this Transform transform) {
            return transform.GetChild(transform.childCount - 1);
        }
        
        public static int Depth(this Transform transform) {
            var depth = 0;
            while(transform.parent != null) {
                depth++;
                transform = transform.parent;
            }

            return depth;
        }
    }
}