using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using VRRecorder.Binary;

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

            var fullPath = Path.GetFullPath(path);
            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            var directory = Path.Combine(projectRoot, "inspection_results");

            if(!Directory.Exists(directory)) {
                Directory.CreateDirectory(directory);
            }

            try {
                var data = File.ReadAllBytes(fullPath);
                var metadata = BinaryRecordingParser.Deserialize(data);

                var count = 0;

                foreach(var audio in metadata.audioRecordings) {
                    if(audio.data == null || audio.data.Length == 0) {
                        Debug.LogWarning($"Audio entry '{audio.streamId}' has no data. Skipping.");
                        continue;
                    }

                    var outPath = Path.Combine(directory, audio.streamId + ".opus");
                    File.WriteAllBytes(outPath, audio.data);
                    count++;
                    Debug.Log($"Extracted: {audio.streamId} ({audio.data.Length} bytes)");
                }

                // Extract annotation audio (voiceovers + branching recordings)
                var allAnnotations = new List<KeyValuePair<string, Core.Annotation>>();
                foreach(var c in metadata.Voiceovers) 
                    allAnnotations.Add(new KeyValuePair<string, Core.Annotation>("voiceover", c));
                foreach(var i in metadata.BranchingRecordings) 
                    allAnnotations.Add(new KeyValuePair<string, Core.Annotation>("branching recording", i));

                foreach(var (type, annotation) in allAnnotations) {
                    var annotationData = BinaryRecordingParser.DeserializeAnnotation(data, annotation);
                    
                    foreach(var audio in annotationData.audioRecordings) {
                        if(audio.data == null || audio.data.Length == 0) continue;
                        
                        var fileName = $"{audio.streamId}.opus";
                        var outPath = Path.Combine(directory, fileName);
                        
                        File.WriteAllBytes(outPath, audio.data);
                        count++;
                        Debug.Log($"Extracted ({type}): {fileName} ({audio.data.Length} bytes)");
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

        [MenuItem("Assets/VR Recorder Inspection/Extract Audio Files", true, 1)]
        private static bool ExtractAudioFilesValidation() {
            var selected = Selection.activeObject;
            if(selected == null) return false;

            var path = AssetDatabase.GetAssetPath(selected);
            return path != null && path.EndsWith(".rec");
        }
    }
}