using System.IO;
using UnityEngine;
using VRRecorder.Core;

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
        
        public static void SaveToRecFile(MotionData motionData, string fileName) {
            if(fileName.EndsWith(".json")) fileName = fileName.Substring(0, fileName.Length - ".json".Length) + ".rec";
            var path = Path.Combine(GetRecordingsPath(), fileName);
            Debug.Log("save to rec file");
        }
        
        public static void ExtractRecFile(string fileName) {
            if(fileName.EndsWith(".json")) fileName = fileName.Substring(0, fileName.Length - ".json".Length) + ".rec";
            var path = Path.Combine(GetRecordingsPath(), fileName);
            Debug.Log("load from rec file");
        }
        
        public static void ClearAuxiliaryFiles() {
            var path = GetRecordingsPath();
            if(!Directory.Exists(path)) return;
            var files = Directory.GetFiles(path);
            foreach(var file in files) {
                if(file.EndsWith(".rec")) continue;
                // File.Delete(file);
                Debug.Log($"Deleted file: {file}");
            }
        }
    }
}