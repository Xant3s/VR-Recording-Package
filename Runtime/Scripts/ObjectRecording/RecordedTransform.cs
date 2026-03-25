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
        private GlobalStateMachine globalStateMachine;
        private ReplayManager replayManager;
        private new Rigidbody rigidbody;
        private bool originalIsKinematic;
        private bool hasStoredOriginalState;

        public bool IsLocalToRecordedParent { get; private set; }



        private void Awake() {
            objectRecorder = FindObjectOfType<ObjectRecorder>();
            globalStateMachine = GlobalStateMachine.Instance;
            replayManager = FindObjectOfType<ReplayManager>();
            rigidbody = GetComponent<Rigidbody>();

            UpdateLocalStatus();
            EnsureUniqueUuid();

            if(Application.isPlaying) {
                objectRecorder?.recordTransforms.Add(uuid, this);

                if(globalStateMachine) {
                    globalStateMachine.onEnableReplayMode.AddListener(OnReplayModeEnabled);
                    globalStateMachine.onDisableReplayMode.AddListener(OnReplayModeDisabled);
                    globalStateMachine.onStartBranchingRecording.AddListener(OnBranchingRecordingStarted);
                    globalStateMachine.onStopBranchingRecording.AddListener(OnBranchingRecordingStopped);

                    UpdateKinematicState();
                }

                if(replayManager) {
                    replayManager.onReplayStart.AddListener(OnReplayStart);
                }
            }
        }

        private void Update() {
            if(Application.isPlaying && globalStateMachine) {
                var state = globalStateMachine.State;
                var isReplayMode = state is not (GlobalState.Idle
                                              or GlobalState.Recording
                                              or GlobalState.RecordingBranchingRecording );

                if(isReplayMode && rigidbody && !rigidbody.isKinematic) {
                    OnReplayModeEnabled();
                }
            }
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

        private void OnTransformParentChanged() {
            UpdateLocalStatus();
        }

        private void UpdateLocalStatus() {
            var hasParent = transform.parent != null;
            var parentHasRecordedTransform = hasParent && transform.parent.GetComponent<RecordedTransform>() != null;
            IsLocalToRecordedParent = parentHasRecordedTransform;
        }

        private void OnDestroy() {
            if(globalStateMachine) {
                globalStateMachine.onEnableReplayMode.RemoveListener(OnReplayModeEnabled);
                globalStateMachine.onDisableReplayMode.RemoveListener(OnReplayModeDisabled);
                globalStateMachine.onStartBranchingRecording.RemoveListener(OnBranchingRecordingStarted);
                globalStateMachine.onStopBranchingRecording.RemoveListener(OnBranchingRecordingStopped);
            }
            if(replayManager) {
                replayManager.onReplayStart.RemoveListener(OnReplayStart);
            }
            usedUuids.Remove(uuid);

            if(Application.isPlaying) {
                objectRecorder?.recordTransforms.Remove(uuid);
            }
        }

        private void OnReplayStart() {
            UpdateKinematicState();
        }

        private void OnReplayModeEnabled() {
            if(!rigidbody) return;
            if(!hasStoredOriginalState) {
                originalIsKinematic = rigidbody.isKinematic;
                hasStoredOriginalState = true;
            }
            SetKinematic(true);
        }

        private void OnReplayModeDisabled() {
            if(hasStoredOriginalState) {
                SetKinematic(originalIsKinematic);
                hasStoredOriginalState = false;
            }
        }

        private void OnBranchingRecordingStarted() {
            if(hasStoredOriginalState) {
                SetKinematic(originalIsKinematic);
            }
        }

        private void OnBranchingRecordingStopped() {
            SetKinematic(true);
        }

        private void UpdateKinematicState() {
            if(!globalStateMachine || !rigidbody) return;

            var state = globalStateMachine.State;
            var isReplayMode = state is not (GlobalState.Idle
                                          or GlobalState.Recording
                                          or GlobalState.RecordingBranchingRecording );

            if(isReplayMode) {
                OnReplayModeEnabled();
            }
        }

        private void SetKinematic(bool value) {
            if(rigidbody) rigidbody.isKinematic = value;
        }
    }
}