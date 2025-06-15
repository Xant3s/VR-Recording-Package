using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRRecorder.ObjectRecording {
    [ExecuteAlways]
    public class RecordedTransform : MonoBehaviour {
        public string uuid;
        
        private static HashSet<string> usedUuids = new();
        private ObjectRecorder objectRecorder;
        
        
        private void Awake() {
            objectRecorder = FindObjectOfType<ObjectRecorder>();
            
            if(string.IsNullOrEmpty(uuid) || usedUuids.Contains(uuid)) {
                uuid = Guid.NewGuid().ToString();
            }
            
            usedUuids.Add(uuid);

            if(Application.isPlaying) {
                objectRecorder?.recordTransforms.Add(uuid, transform);
            }
        }
        
        private void OnDestroy() {
            usedUuids.Remove(uuid);
            
            if(Application.isPlaying) {
                objectRecorder?.recordTransforms.Remove(uuid);
            }
        }
    }
}