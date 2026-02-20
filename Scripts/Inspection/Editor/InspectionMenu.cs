using UnityEditor;
using UnityEngine;
using System.IO;
using System.Diagnostics;

namespace VRRecorder.Editor {
    public static class InspectionMenu {
        [MenuItem("VR Recorder/Open Inspection Results")]
        public static void OpenInspectionResults() {
            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            var path = Path.Combine(projectRoot, "inspection_results");

            if(!Directory.Exists(path)) {
                Directory.CreateDirectory(path);
            }

            Application.OpenURL($"file://{path}");
        }

        private static string GetSelectedBinrecPath() {
            var selectedObject = Selection.activeObject;
            if (selectedObject == null) return null;

            var path = AssetDatabase.GetAssetPath(selectedObject);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".binrec")) {
                return null;
            }

            return Path.GetFullPath(path);
        }

        [MenuItem("Assets/VR Recorder Inspection/Extract JSON", false, 2)]
        public static void ExtractJSON() {
            RunScript(false, true);
        }
        
        [MenuItem("Assets/VR Recorder Inspection/Extract JSON", true, 2)]
        private static bool ExtractJSONValidation() => GetSelectedBinrecPath() != null;

        [MenuItem("Assets/VR Recorder Inspection/Inspect Structure", false, 3)]
        public static void InspectStructure() {
            RunScript(true, false);
        }

        [MenuItem("Assets/VR Recorder Inspection/Inspect Structure", true, 3)]
        private static bool InspectStructureValidation() => GetSelectedBinrecPath() != null;

        [MenuItem("Assets/VR Recorder Inspection/Inspect All", false, 4)]
        public static void InspectAll() {
            VRRecorder.Editor.Inspection.AudioExtractor.ExtractAudioFiles();
            RunScript(false, false);
        }

        [MenuItem("Assets/VR Recorder Inspection/Inspect All", true, 4)]
        private static bool InspectAllValidation() => GetSelectedBinrecPath() != null;

        private static void RunScript(bool skipJson, bool jsonOnly) {
            string filePath = GetSelectedBinrecPath();
            if (filePath == null) {
                UnityEngine.Debug.LogError("Selected file is not a .binrec file.");
                return;
            }

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            
            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.CreateNoWindow = false;
            startInfo.UseShellExecute = true;

            if (jsonOnly) {
                string scriptPath = Path.Combine(projectRoot, "scripts", "helpers", "inspect_binary.ps1");
                startInfo.FileName = "powershell.exe";
                startInfo.Arguments = $"-ExecutionPolicy Bypass -File \"{scriptPath}\" \"{filePath}\"";
            } else {
                string scriptPath = Path.Combine(projectRoot, "scripts", "inspect_binary.bat");
                startInfo.FileName = scriptPath;
                startInfo.Arguments = skipJson ? $"\"{filePath}\" --skip-json" : $"\"{filePath}\"";
            }

            UnityEngine.Debug.Log($"Running inspection script for: {filePath}");

            try {
                using (Process process = Process.Start(startInfo)) {
                    process.WaitForExit(); 
                }
                UnityEngine.Debug.Log("Inspection completed.");
                OpenInspectionResults();
            } catch (System.Exception ex) {
                UnityEngine.Debug.LogError($"Failed to run inspection script: {ex.Message}");
            }
        }
    }
}