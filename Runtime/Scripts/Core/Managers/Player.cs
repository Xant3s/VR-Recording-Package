using System;
using UnityEngine;
using VRRecorder.Binary;

namespace VRRecorder.Core {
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

        public virtual void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeSeek, Func<int, Frame?> getFrame) {
        }

        public virtual void StopReplay() {
        }
    }
}