using System.IO;
using UnityEditor;
using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.Core;

namespace VRRecorder.Editor.Inspection {
    public static class AudioExtractor {
        [MenuItem("Assets/VR Recorder Inspection/Extract Audio Files", false, 1)]
        internal static void ExtractAudioFiles() {
            var selectedObject = Selection.activeObject;
            if(selectedObject == null) return;

            var path = AssetDatabase.GetAssetPath(selectedObject);
            if(string.IsNullOrEmpty(path) || !path.EndsWith(".rec")) {
                Debug.LogError("Selected file is not a .rec file.");
                return;
            }

            // Using full system path for File operations
            string fullPath = Path.GetFullPath(path);
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string directory = Path.Combine(projectRoot, "inspection_results");

            if(!Directory.Exists(directory)) {
                Directory.CreateDirectory(directory);
            }

            try {
                byte[] data = File.ReadAllBytes(fullPath);
                var metadata = BinaryRecordingSerializer.Deserialize(data);

                int count = 0;

                // Extract main recording audio
                foreach(var audio in metadata.audioRecordings) {
                    if(audio.data == null || audio.data.Length == 0) {
                        Debug.LogWarning($"Audio entry '{audio.streamId}' has no data. Skipping.");
                        continue;
                    }

                    string outPath = Path.Combine(directory, audio.streamId + ".opus");
                    File.WriteAllBytes(outPath, audio.data);
                    count++;
                    Debug.Log($"Extracted: {audio.streamId} ({audio.data.Length} bytes)");
                }

                // Extract annotation audio (commentaries + insertions)
                var allAnnotations = new System.Collections.Generic.List<VRRecorder.Core.Annotation>();
                allAnnotations.AddRange(metadata.commentaries);
                allAnnotations.AddRange(metadata.insertions);

                foreach(var annotation in allAnnotations) {
                    var annotationData = BinaryRecordingSerializer.DeserializeAnnotation(data, annotation);
                    foreach(var audio in annotationData.audioRecordings) {
                        if(audio.data == null || audio.data.Length == 0) continue;
                        string outPath = Path.Combine(directory, audio.streamId + ".opus");
                        File.WriteAllBytes(outPath, audio.data);
                        count++;
                        Debug.Log($"Extracted (annotation): {audio.streamId} ({audio.data.Length} bytes)");
                    }
                }

                if(count > 0) {
                    Debug.Log($"Successfully extracted {count} audio files to {directory}");
                    AssetDatabase.Refresh();
                    Application.OpenURL($"file://{directory}");
                }
                else {
                    Debug.Log("No audio recordings found in this file.");
                }
            }
            catch(System.Exception ex) {
                Debug.LogError($"Failed to extract audio: {ex.Message}\n{ex.StackTrace}");
            }
        }

        // Validation to enable/disable the menu item
        [MenuItem("Assets/VR Recorder Inspection/Extract Audio Files", true, 1)]
        private static bool ExtractAudioFilesValidation() {
            var selected = Selection.activeObject;
            if(selected == null) return false;

            var path = AssetDatabase.GetAssetPath(selected);
            return path != null && path.EndsWith(".rec");
        }
    }
}