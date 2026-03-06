using System;
using System.Collections.Generic;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.ObjectRecording {
    [ExecuteAlways]
    public class RecordedTransform : MonoBehaviour {
        public string uuid;

        private static HashSet<string> UsedUuids = new();
        private ObjectRecorder objectRecorder;
        private ReplayManager replayManager;
        private new Rigidbody rigidbody;


        private void Awake() {
            objectRecorder = FindObjectOfType<ObjectRecorder>();
            replayManager = FindObjectOfType<ReplayManager>();
            rigidbody = GetComponent<Rigidbody>();

            if(string.IsNullOrEmpty(uuid) || UsedUuids.Contains(uuid)) {
                uuid = Guid.NewGuid().ToString();
            }

            UsedUuids.Add(uuid);

            if(Application.isPlaying) {
                objectRecorder?.recordTransforms.Add(uuid, transform);
            }

            replayManager?.onReplayStart?.AddListener(EnableKinematic);
            replayManager?.onReplayFinished?.AddListener(DisableKinematic);
        }

        private void OnDestroy() {
            replayManager?.onReplayStart?.RemoveListener(EnableKinematic);
            replayManager?.onReplayFinished?.RemoveListener(DisableKinematic);
            UsedUuids.Remove(uuid);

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