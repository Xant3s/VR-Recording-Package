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
        private new Rigidbody rigidbody;
        
        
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
            
            replayManager?.OnReplayStart?.AddListener(EnableKinematic);
            replayManager?.OnReplayFinished?.AddListener(DisableKinematic);
        }
        
        private void OnDestroy() {
            replayManager?.OnReplayStart?.RemoveListener(EnableKinematic);
            replayManager?.OnReplayFinished?.RemoveListener(DisableKinematic);
            usedUuids.Remove(uuid);
            
            if(Application.isPlaying) {
                objectRecorder?.recordTransforms.Remove(uuid);
            }
        }
        
        private void EnableKinematic() {
            if(rigidbody) rigidbody.isKinematic = true;
        }
        
        private void DisableKinematic() {
            if(rigidbody) rigidbody.isKinematic = false;
        }
    }
}