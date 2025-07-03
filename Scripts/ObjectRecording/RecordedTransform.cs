using System;
using System.Collections.Generic;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.ObjectRecording {
    [ExecuteAlways]
    public class RecordedTransform : MonoBehaviour {
        public string uuid;
        
        private static HashSet<string> usedUuids = new();
        private ObjectRecorder objectRecorder;
        private ReplayManager replayManager;
        private Rigidbody rigidbody;
        
        
        private void Awake() {
            objectRecorder = FindObjectOfType<ObjectRecorder>();
            replayManager = FindObjectOfType<ReplayManager>();
            rigidbody = GetComponent<Rigidbody>();
            
            if(string.IsNullOrEmpty(uuid) || usedUuids.Contains(uuid)) {
                uuid = Guid.NewGuid().ToString();
            }
            
            usedUuids.Add(uuid);

            if(Application.isPlaying) {
                objectRecorder?.recordTransforms.Add(uuid, transform);
            }
            
            replayManager?.OnReplayStart.AddListener(() => {
                if(rigidbody) rigidbody.isKinematic = true;
            });
            replayManager?.OnReplayFinished.AddListener(() => {
                if(rigidbody) rigidbody.isKinematic = false;
            });
        }
        
        private void OnDestroy() {
            usedUuids.Remove(uuid);
            
            if(Application.isPlaying) {
                objectRecorder?.recordTransforms.Remove(uuid);
            }
        }
    }
}