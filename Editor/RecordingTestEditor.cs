using UnityEngine;
using UnityEditor;
using VRRecorder.Utils;

namespace VRRecorder.Editor {
    [CustomEditor(typeof(RecordingTest))]
    public class RecordingTestEditor : UnityEditor.Editor {
        public override void OnInspectorGUI() {
            DrawDefaultInspector();
            
            GUILayout.Space(10);
            if (GUILayout.Button("Start Recording Test", GUILayout.Height(30))) {
                ((RecordingTest)target).StartRecordingTest();
            }
        }
    }
}
