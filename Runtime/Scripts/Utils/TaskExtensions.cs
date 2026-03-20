using System.Collections;
using System.Threading.Tasks;
using UnityEngine;

namespace VRRecorder.Utils {
    public static class TaskExtensions {
        /// <summary>
        /// Allows a Task to be yielded in a Unity Coroutine.
        /// </summary>
        public static IEnumerator AsCoroutine(this Task task) {
            while(!task.IsCompleted) {
                yield return null;
            }

            if(task.IsFaulted) {
                if(task.Exception != null) {
                    throw task.Exception;
                }
            }
        }

        /// <summary>
        /// Extension method to run a Task as a Unity Coroutine on a given MonoBehaviour.
        /// </summary>
        public static void RunAsCoroutine(this Task task, MonoBehaviour runner) {
            runner.StartCoroutine(task.AsCoroutine());
        }
    }
}
