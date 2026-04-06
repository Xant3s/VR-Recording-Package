using UnityEditor;
using UnityEngine;
using System.IO;
using System.Diagnostics;

namespace VRRecorder.Editor {
    public static class FlatBufferGeneratorMenu {
        [MenuItem("VR Recorder/Generate FlatBuffers")]
        public static void GenerateFlatBuffers() {
            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            var packagePath = Path.Combine(projectRoot, "Packages", "com.samueltruman.vrrecorder");

            var schemaFile = Path.Combine(packagePath, "Runtime", "Scripts", "Binary", "Serialization", "recording.fbs");
            var outputDir = Path.Combine(packagePath, "Runtime", "Scripts", "Binary", "Serialization", "FlatBuffers_Generated");
            var flatcPath = Path.Combine(packagePath, "Plugins", "FlatBuffers", "flatc.exe");

            if(!File.Exists(flatcPath)) {
                UnityEngine.Debug.LogError($"FlatBuffers compiler (flatc.exe) not found at: {flatcPath}");
                return;
            }

            if(!File.Exists(schemaFile)) {
                UnityEngine.Debug.LogError($"Schema file not found at: {schemaFile}");
                return;
            }

            if(!Directory.Exists(outputDir)) {
                Directory.CreateDirectory(outputDir);
            }

            UnityEngine.Debug.Log($"Generating FlatBuffers code from {schemaFile}...");

            var startInfo = new ProcessStartInfo {
                FileName = flatcPath,
                Arguments = $"--csharp -o \"{outputDir}\" \"{schemaFile}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            try {
                using var process = Process.Start(startInfo);
                var output = process.StandardOutput.ReadToEnd();
                var error = process.StandardError.ReadToEnd();
                process.WaitForExit();

                if(process.ExitCode == 0) {
                    UnityEngine.Debug.Log("FlatBuffers generation successful.");
                    FlattenDirectoryStructure(outputDir);
                    AssetDatabase.Refresh();
                    UnityEngine.Debug.Log($"Generated code in {outputDir}");
                }
                else {
                    UnityEngine.Debug.LogError($"FlatBuffers generation failed with exit code {process.ExitCode}.\nOutput: {output}\nError: {error}");
                }
            }
            catch(System.Exception ex) {
                UnityEngine.Debug.LogError($"Failed to run flatc: {ex.Message}");
            }
        }

        private static void FlattenDirectoryStructure(string outputDir) {
            var nestedPath = Path.Combine(outputDir, "VRRecorder", "Binary");

            if(Directory.Exists(nestedPath)) {
                var files = Directory.GetFiles(nestedPath, "*.cs");
                foreach(var file in files) {
                    var fileName = Path.GetFileName(file);
                    var destFile = Path.Combine(outputDir, fileName);

                    if(File.Exists(destFile)) {
                        File.Delete(destFile);
                    }

                    File.Move(file, destFile);
                }

                Directory.Delete(Path.Combine(outputDir, "VRRecorder"), true);
            }
        }
    }
}