using System;
using System.Collections.Generic;
using UnityEngine;
using VRRecorder.Core;
using VRRecorder.Binary;
using VRRecorder.Utils;
using Metadata = VRRecorder.Core.Metadata;

namespace VRRecorder.ObjectRecording {
    public class ObjectReplay : Player {
        private ObjectRecorder objectRecorder;
        private readonly List<(string id, Transform transform)> sortedTransforms = new();
        private readonly Dictionary<string, ObjectKeyframe> objectDataMap = new();


        private void Awake() {
            objectRecorder = FindObjectOfType<ObjectRecorder>();
        }

        public override void StartReplay(Metadata metadata) {
            RefreshSortedTransforms();
        }

        private void RefreshSortedTransforms() {
            sortedTransforms.Clear();
            if(objectRecorder?.recordTransforms == null) return;

            foreach(var (id, recordedTransform) in objectRecorder.recordTransforms) {
                if(recordedTransform != null) {
                    sortedTransforms.Add((id, recordedTransform.transform));
                }
            }

            // Sort by hierarchy depth (parent before child)
            sortedTransforms.Sort((a, b) => a.transform.Depth().CompareTo(b.transform.Depth()));
        }

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            if(batch == null || objectRecorder?.recordTransforms == null) return;
            var frame = batch.frames[localFrameIndex];
            ApplyObjectsFromFrame(frame);
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeSeek,
            Func<int, Core.Frame?> getFrame) {
            if(objectRecorder?.recordTransforms == null) return;

            // Find the nearest keyframe at or before targetFrameIndex
            var startIdx = targetFrameIndex;
            while(startIdx > 0) {
                var f = getFrame(startIdx);
                if(f.HasValue && f.Value.isKeyframe) break;
                startIdx--;
            }

            // Apply all frames from the keyframe to the target index
            for(var i = startIdx; i <= targetFrameIndex; i++) {
                var f = getFrame(i);
                if(f.HasValue) ApplyObjectsFromFrame(f.Value);
            }
        }

        private void ApplyObjectsFromFrame(Core.Frame frame) {
            if(frame.objects == null) return;

            if(sortedTransforms.Count != objectRecorder.recordTransforms.Count) {
                RefreshSortedTransforms();
            }

            // Map ID to data for a quick lookup in sorted order
            objectDataMap.Clear();
            foreach(var obj in frame.objects) {
                objectDataMap[obj.transformId] = obj;
            }

            // Apply in hierarchical order
            foreach(var (id, t) in sortedTransforms) {
                if(t == null) continue;

                if(objectDataMap.TryGetValue(id, out var data)) {
                    if(data.isLocal) {
                        t.localPosition = data.position;
                        t.localRotation = data.rotation;
                    }
                    else {
                        t.position = data.position;
                        t.rotation = data.rotation;
                    }
                }
            }
        }
    }
}