using UnityEngine;
using System.IO;
using VRRecorder.Utils;

namespace VRRecorder {
    /// <summary>
    /// Utility script to purge all files in the recordings folder when the application quits.
    /// Useful for development to keep the recordings folder clean.
    /// </summary>
    public class RecFilePurger : MonoBehaviour {
        private void OnApplicationQuit() {
            var path = FileUtils.GetRecordingsPath();
            if (Directory.Exists(path)) {
                var files = Directory.GetFiles(path);
                int deletedCount = 0;
                int errorCount = 0;

                foreach (var file in files) {
                    try {
                        File.Delete(file);
                        deletedCount++;
                    } catch (System.Exception e) {
                        Debug.LogError($"[RecFilePurger] Failed to delete {file}: {e.Message}");
                        errorCount++;
                    }
                }

                if (deletedCount > 0 || errorCount > 0) {
                    Debug.Log($"[RecFilePurger] Finished purging recordings. Deleted: {deletedCount}, Errors: {errorCount}");
                }
            } else {
                Debug.LogWarning($"[RecFilePurger] Recordings directory not found at: {path}");
            }
        }
    }
}
