using System.Threading;

namespace VRRecorder.Binary {
    /// <summary>
    /// Represents a stream of data (Frames, Audio) that needs to be loaded from a file
    /// and serviced by a background thread.
    /// </summary>
    public interface IStream {
        /// <summary>
        /// Updates the current playback position.
        /// Call from Main Thread.
        /// </summary>
        void UpdatePosition(float time, int frameIndex);

        /// <summary>
        /// Services the stream (loads data) on the background thread.
        /// </summary>
        void Service(CancellationToken ct);

        /// <summary>
        /// Evicts old data.
        /// Call from Main Thread.
        /// </summary>
        void Evict();

        /// <summary>
        /// Cleans up resources.
        /// </summary>
        void Dispose();
    }
}
