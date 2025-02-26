using System.IO;
using UnityEngine;

namespace VRRecorder.Utils {
    public static class FileUtils {
        public static string GetRecordingsPath() {
            const string recordingFolderName = "Recordings";
#if UNITY_EDITOR
            return Path.Combine(Application.dataPath, recordingFolderName);
#elif UNITY_ANDROID    
            // Retrieve the root of external storage (e.g., /storage/emulated/0)
            var environment = new AndroidJavaClass("android.os.Environment");
            var externalStorageDir = environment.CallStatic<AndroidJavaObject>("getExternalStorageDirectory");
            var rootPath = externalStorageDir.Call<string>("getAbsolutePath");

            // Create custom folder (this will be alongside system folders like Downloads)
            return Path.Combine(rootPath, recordingFolderName);
#else
            return Path.Combine(Application.persistentDataPath, recordingFolderName);
#endif
        }
    }
}