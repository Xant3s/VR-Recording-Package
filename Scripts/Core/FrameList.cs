using System;
using System.Collections;
using System.Collections.Generic;

namespace VRRecorder.Core {
    /// <summary>
    /// Wrapper for frame storage with two modes:
    /// - List mode: backed by List&lt;Frame&gt; (recording, full in-memory replay)
    /// - Sparse mode: backed by Frame[] (streaming replay with sliding window)
    /// </summary>
    public class FrameList : IEnumerable<Frame> {
        private List<Frame> _list;
        private Frame[] _sparse;
        private int _totalCount;
        private int _framesPerSecond;

        /// <summary>
        /// Creates a FrameList in list mode (default for recording).
        /// </summary>
        public FrameList() {
            _list = new List<Frame>();
        }

        /// <summary>
        /// Creates a FrameList in sparse mode (streaming replay).
        /// </summary>
        public FrameList(int totalFrameCount, int framesPerSecond) {
            _sparse = new Frame[totalFrameCount];
            _totalCount = totalFrameCount;
            _framesPerSecond = framesPerSecond;
            _list = null;
        }

        public bool IsSparseMode => _sparse != null;

        public int Count => IsSparseMode ? _totalCount : _list.Count;

        public Frame this[int index] {
            get {
                if (IsSparseMode) {
                    if (index >= 0 && index < _totalCount)
                        return _sparse[index]; // may be null if not loaded
                    return null;
                }
                if (index >= 0 && index < _list.Count)
                    return _list[index];
                return null;
            }
        }

        /// <summary>
        /// Returns true if the frame at the given index is loaded and available.
        /// </summary>
        public bool IsLoaded(int index) {
            if (IsSparseMode)
                return index >= 0 && index < _totalCount && _sparse[index] != null;
            return index >= 0 && index < _list.Count;
        }

        /// <summary>
        /// Returns the timestamp for a frame. Sparse mode computes from frame rate.
        /// </summary>
        public float GetTimestamp(int index) {
            if (IsSparseMode) {
                if (index >= 0 && index < _totalCount)
                    return (float)index / _framesPerSecond;
                return 0;
            }
            if (index >= 0 && index < _list.Count)
                return _list[index].timestamp;
            return 0;
        }

        /// <summary>
        /// Binary search for the frame closest to the given timestamp.
        /// </summary>
        public int FindFrameForTimestamp(float timestamp) {
            if (IsSparseMode) {
                // Computed timestamps: index = timestamp * fps
                int idx = (int)(timestamp * _framesPerSecond + 0.5f);
                return Math.Clamp(idx, 0, Math.Max(0, _totalCount - 1));
            }
            return BinarySearchTimestamp(_list, timestamp);
        }

        /// <summary>
        /// Returns the last frame.
        /// </summary>
        public Frame LastFrame() {
            if (IsSparseMode) {
                if (_totalCount == 0) return null;
                return _sparse[_totalCount - 1];
            }
            if (_list.Count == 0) return null;
            return _list[_list.Count - 1];
        }

        /// <summary>
        /// Returns all timestamps as an array.
        /// </summary>
        public float[] GetAllTimestamps() {
            if (IsSparseMode) {
                var ts = new float[_totalCount];
                for (int i = 0; i < _totalCount; i++)
                    ts[i] = (float)i / _framesPerSecond;
                return ts;
            }
            var result = new float[_list.Count];
            for (int i = 0; i < _list.Count; i++)
                result[i] = _list[i].timestamp;
            return result;
        }

        #region List Mode Operations

        public void Add(Frame frame) {
            _list?.Add(frame);
        }

        public void AddRange(List<Frame> frames) {
            _list?.AddRange(frames);
        }

        #endregion

        /// <summary>
        /// Builds a precomputed index of frames that contain events.
        /// Returns (frameIndex, events) pairs for efficient event seeking.
        /// </summary>
        public IReadOnlyList<(int frameIndex, List<Event> events)> GetEventIndex() {
            var index = new List<(int frameIndex, List<Event> events)>();
            int count = Count;
            for (int i = 0; i < count; i++) {
                var frame = this[i];
                if (frame?.events != null && frame.events.Count > 0) {
                    index.Add((i, frame.events));
                }
            }
            return index;
        }

        #region Sparse Mode Operations

        /// <summary>
        /// Set a frame at the given index. Sparse mode only.
        /// </summary>
        public void SetFrame(int index, Frame frame) {
            if (_sparse != null && index >= 0 && index < _totalCount) {
                _sparse[index] = frame;
            }
        }

        /// <summary>
        /// Clear a frame at the given index (eviction). Sparse mode only.
        /// </summary>
        public void ClearFrame(int index) {
            if (_sparse != null && index >= 0 && index < _totalCount) {
                _sparse[index] = null;
            }
        }

        /// <summary>
        /// Clear all frames in the given range [start, end). Sparse mode only.
        /// </summary>
        public void ClearRange(int start, int end) {
            if (_sparse == null) return;
            start = Math.Max(0, start);
            end = Math.Min(_totalCount, end);
            for (int i = start; i < end; i++) {
                _sparse[i] = null;
            }
        }

        #endregion

        public IEnumerator<Frame> GetEnumerator() {
            if (IsSparseMode) {
                for (int i = 0; i < _totalCount; i++) {
                    if (_sparse[i] != null) yield return _sparse[i];
                }
            } else {
                foreach (var frame in _list) {
                    yield return frame;
                }
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private static int BinarySearchTimestamp(List<Frame> list, float target) {
            if (list.Count == 0) return 0;
            int lo = 0, hi = list.Count - 1;
            while (lo < hi) {
                int mid = lo + (hi - lo) / 2;
                if (list[mid].timestamp < target)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            if (lo > 0) {
                float deltaLo = Math.Abs(list[lo].timestamp - target);
                float deltaPrev = Math.Abs(list[lo - 1].timestamp - target);
                if (deltaPrev <= deltaLo)
                    return lo - 1;
            }
            return lo;
        }
    }
}
