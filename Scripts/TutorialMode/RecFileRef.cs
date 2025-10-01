using System;
using UnityEditor;
using UnityEngine;

namespace VRRecorder.Tutorial {
    [Serializable]
    public class RecFileRef {
        [SerializeField] private DefaultAsset file;
        [SerializeField] private string relativePath;

        
        public string RelativePath => relativePath;
        
        public string FullPath => System.IO.Path.Combine(Application.streamingAssetsPath, relativePath);
    }
}