using System;
using System.Collections.Generic;
using UnityEngine;
using VRRecorder.Core;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace VRRecorder.ObjectRecording {
    [ExecuteAlways]
    public class RecordedTransform : MonoBehaviour {
        public string uuid;

        private static readonly HashSet<string> usedUuids = new();
        private ObjectRecorder objectRecorder;
        private ReplayManager replayManager;
        private new Rigidbody rigidbody;


        private void Awake() {
            objectRecorder = FindObjectOfType<ObjectRecorder>();
            replayManager = FindObjectOfType<ReplayManager>();
            rigidbody = GetComponent<Rigidbody>();

            EnsureUniqueUuid();

            if(Application.isPlaying) {
                objectRecorder?.recordTransforms.Add(uuid, transform);
            }

            replayManager?.onReplayStart?.AddListener(EnableKinematic);
            replayManager?.onReplayFinished?.AddListener(DisableKinematic);
        }

#if UNITY_EDITOR
        private void OnValidate() {
            if(Application.isPlaying) return;
            EditorApplication.delayCall += () => {
                if(this == null) return;
                if(string.IsNullOrEmpty(uuid)) {
                    uuid = Guid.NewGuid().ToString();
                    EditorUtility.SetDirty(this);
                    return;
                }
                foreach(var other in FindObjectsOfType<RecordedTransform>()) {
                    if(other != this && other.uuid == uuid) {
                        uuid = Guid.NewGuid().ToString();
                        EditorUtility.SetDirty(this);
                        return;
                    }
                }
            };
        }
#endif

        private void EnsureUniqueUuid() {
            if(string.IsNullOrEmpty(uuid) || usedUuids.Contains(uuid)) {
                uuid = Guid.NewGuid().ToString();
            }

            usedUuids.Add(uuid);
        }

        private void OnDestroy() {
            replayManager?.onReplayStart?.RemoveListener(EnableKinematic);
            replayManager?.onReplayFinished?.RemoveListener(DisableKinematic);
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