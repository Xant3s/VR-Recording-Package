using System;
using UnityEngine;
using VRRecorder.Binary;
using Metadata = VRRecorder.Core.Metadata;

namespace Core {
    public abstract class Recorder : MonoBehaviour {
        public virtual void StartRecording(Metadata metadata) {
        }

        /// <summary>
        /// Start recording with streaming support. Default forwards to non-streaming overload.
        /// </summary>
        public virtual void StartRecording(Metadata metadata, StreamingRecordingWriter writer) {
            StartRecording(metadata);
        }

        public virtual void RecordFrame(Metadata metadata, ref VRRecorder.Core.Frame frame, float timestamp) {
        }

        public virtual void StopRecording(Metadata metadata) {
        }
    }


    public abstract class Player : MonoBehaviour {
        public virtual bool IsReady => true;

        public virtual void Init(Metadata data) {
        }

        public virtual void StartReplay(Metadata metadata) {
        }

        /// <summary>
        /// Called by ReplayManager in the exact frame all players are ready.
        /// Override to perform synchronized start (e.g. AudioSource.Play).
        /// </summary>
        public virtual void BeginPlayback() {
        }

        public virtual void Pause() {
        }

        public virtual void EvaluateNextKeyframe(Metadata metadata, int currentFrameIndex) {
        }

        public virtual void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
        }

        public virtual void EvaluateKeyframeAtIndex(Metadata metadata, int frameIndex) {
        }

        public virtual void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeJumping,
            Func<int, VRRecorder.Core.Frame?> getFrame) {
        }

        public virtual void StopReplay() {
        }
    }
}