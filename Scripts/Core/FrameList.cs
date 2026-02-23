using System;
using System.Collections;
using System.Collections.Generic;

namespace VRRecorder.Core {
    /// <summary>
    /// Drop-in replacement for List&lt;Frame&gt; with dual mode:
    /// - List mode: backed by List&lt;Frame&gt; (recording, short replays)
    /// - Window mode: backed by FrameWindow (long replay with sliding window)
    /// Transparent to consumers via indexer and IEnumerable.
    /// </summary>
    public class FrameList : IEnumerable<Frame> {
        // List mode
        private List<Frame> _list;

        // Window mode
        private Binary.FrameWindow _window;
        private float[] _timestamps;
        private int _totalCount;
        private IReadOnlyList<(int frameIndex, List<Event> events)> _eventIndex;

        /// <summary>
        /// Creates a FrameList in list mode (default for recording and short replays).
        /// </summary>
        public FrameList() {
            _list = new List<Frame>();
        }

        /// <summary>
        /// Creates a FrameList in window mode (for long recording replay with sliding window).
        /// </summary>
        /// <param name="window">The FrameWindow providing sparse frame storage</param>
        /// <param name="timestamps">Pre-built timestamp array (one per frame, from ChunkMap)</param>
        /// <param name="totalFrameCount">Total declared frame count from metadata</param>
        /// <param name="eventIndex">Pre-built event index from ChunkMap (can be null)</param>
        public FrameList(Binary.FrameWindow window, float[] timestamps, int totalFrameCount,
            IReadOnlyList<(int frameIndex, List<Event> events)> eventIndex) {
            _window = window;
            _timestamps = timestamps;
            _totalCount = totalFrameCount;
            _eventIndex = eventIndex;
            _list = null;
        }

        public bool IsWindowMode => _window != null;

        public int Count => IsWindowMode ? _totalCount : _list.Count;

        public Frame this[int index] {
            get {
                if (IsWindowMode)
                    return _window[index];
                return _list[index];
            }
        }

        /// <summary>
        /// Returns true if the frame at the given index is available for access.
        /// List mode: true if index is within loaded range.
        /// Window mode: true if the frame is in the sliding window.
        /// </summary>
        public bool IsLoaded(int index) {
            if (IsWindowMode)
                return _window.IsLoaded(index);
            return index >= 0 && index < _list.Count;
        }

        /// <summary>
        /// Returns the timestamp for a frame without requiring the frame to be loaded.
        /// Window mode uses the pre-built timestamp array; list mode reads from the frame.
        /// </summary>
        public float GetTimestamp(int index) {
            if (IsWindowMode) {
                if (index >= 0 && index < _timestamps.Length)
                    return _timestamps[index];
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
            if (IsWindowMode) {
                return BinarySearchTimestamp(_timestamps, _totalCount, timestamp);
            }
            // List mode: linear search (same as original ReplayManager.JumpToTime)
            return BinarySearchTimestamp(_list, timestamp);
        }

        /// <summary>
        /// Returns the last frame. Replaces [^1] usage.
        /// </summary>
        public Frame LastFrame() {
            if (IsWindowMode)
                return _window[_totalCount - 1];
            return _list[_list.Count - 1];
        }

        /// <summary>
        /// Returns all timestamps as an array. Window mode returns the pre-built array.
        /// List mode builds a new array from frame data.
        /// </summary>
        public float[] GetAllTimestamps() {
            if (IsWindowMode)
                return _timestamps;
            var ts = new float[_list.Count];
            for (int i = 0; i < _list.Count; i++)
                ts[i] = _list[i].timestamp;
            return ts;
        }

        /// <summary>
        /// Returns the pre-built event index (window mode only, null in list mode).
        /// </summary>
        public IReadOnlyList<(int frameIndex, List<Event> events)> GetEventIndex() {
            return _eventIndex;
        }

        #region List Mode Operations

        public void Add(Frame frame) {
            _list.Add(frame);
        }

        public void AddRange(List<Frame> frames) {
            _list.AddRange(frames);
        }

        #endregion

        #region Window Mode Operations

        /// <summary>
        /// Loads a batch of frames into the window. Window mode only.
        /// </summary>
        public void LoadBatch(int startIndex, List<VRRecorder.Core.Frame> frames, int chunkIdx) {
             _window?.LoadBatch(startIndex, frames, chunkIdx);
        }

        /// <summary>
        /// Updates the metadata for an active window-mode replay.
        /// </summary>
        public void UpdateMetadata(float[] timestamps, int totalFrameCount, IReadOnlyList<(int frameIndex, List<Event> events)> eventIndex) {
            if (!IsWindowMode) throw new InvalidOperationException("Can only update metadata in window mode.");
            _timestamps = timestamps;
            _totalCount = totalFrameCount;
            _eventIndex = eventIndex;
            _window.SetTotalFrameCount(totalFrameCount);
        }

        #endregion

        #region IEnumerable

        public IEnumerator<Frame> GetEnumerator() {
            if (IsWindowMode) {
                // In window mode, iterate only loaded frames in order
                return _window.GetLoadedFramesEnumerator();
            }
            return _list.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        #endregion

        #region Binary Search Helpers

        private static int BinarySearchTimestamp(float[] timestamps, int count, float target) {
            if (count == 0) return 0;
            int lo = 0, hi = count - 1;
            while (lo < hi) {
                int mid = lo + (hi - lo) / 2;
                if (timestamps[mid] < target)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            // lo is the first index >= target; check if lo-1 is closer
            if (lo > 0) {
                float deltaLo = Math.Abs(timestamps[lo] - target);
                float deltaPrev = Math.Abs(timestamps[lo - 1] - target);
                if (deltaPrev <= deltaLo)
                    return lo - 1;
            }
            return lo;
        }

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

        #endregion
    }
}
