using UnityEditor;
using UnityEngine;
using System.IO;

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
    }
}