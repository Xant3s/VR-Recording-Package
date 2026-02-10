using System.IO;
using UnityEditor;
using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.Core;

namespace VRRecorder.Editor.Inspection {
    public static class AudioExtractor {
        [MenuItem("Assets/VR Recorder Inspection/Extract Audio Files")]
        private static void ExtractAudioFiles() {
            var selectedObject = Selection.activeObject;
            if (selectedObject == null) return;

            var path = AssetDatabase.GetAssetPath(selectedObject);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".binrec")) {
                Debug.LogError("Selected file is not a .binrec file.");
                return;
            }

            // Using full system path for File operations
            string fullPath = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(fullPath);

            try {
                // 1. Load the recording (only active index table is loaded by default)
                byte[] data = File.ReadAllBytes(fullPath);
                MotionData motionData = BinaryRecordingSerializer.Deserialize(data);

                if (motionData.audioRecordings == null || motionData.audioRecordings.Count == 0) {
                    Debug.Log("No audio recordings found in this file (referenced by active index).");
                    return;
                }

                // 2. Extract files
                int count = 0;
                foreach (var audio in motionData.audioRecordings) {
                    if (audio.data == null || audio.data.Length == 0) {
                        Debug.LogWarning($"Audio entry '{audio.fileName}' has no data. Skipping.");
                        continue;
                    }

                    string outPath = Path.Combine(directory, audio.fileName);
                    
                    // Safety check: Don't overwrite if it's not what we expect? 
                    // Actually, overwriting is probably desired if re-extracting.
                    
                    File.WriteAllBytes(outPath, audio.data);
                    count++;
                    Debug.Log($"Extracted: {audio.fileName} ({audio.data.Length} bytes)");
                }

                if (count > 0) {
                    Debug.Log($"Successfully extracted {count} audio files to {directory}");
                    AssetDatabase.Refresh(); // Refresh so they show up in Unity
                }

            } catch (System.Exception ex) {
                Debug.LogError($"Failed to extract audio: {ex.Message}\n{ex.StackTrace}");
            }
        }

        // Validation to enable/disable the menu item
        [MenuItem("Assets/VR Recorder/Extract Audio Files", true)]
        private static bool ExtractAudioFilesValidation() {
            var selected = Selection.activeObject;
            if (selected == null) return false;
            
            var path = AssetDatabase.GetAssetPath(selected);
            return path != null && path.EndsWith(".binrec");
        }
    }
}
