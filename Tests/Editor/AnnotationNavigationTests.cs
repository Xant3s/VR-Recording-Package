using System.Collections.Generic;
using NUnit.Framework;
using VRRecorder.Core;
using VRRecorder.Utils;

// AI-Generated
namespace VRRecorder.Tests {
    [TestFixture]
    public class AnnotationNavigationTests {
        private Metadata metadata;

        private static Annotation Voiceover(float timestamp, float duration) {
            return new Annotation { timestamp = timestamp, durationInSeconds = duration, streamId = $"vo_{timestamp}" };
        }

        private static Annotation BranchingRec(float timestamp, float duration) {
            return new Annotation { timestamp = timestamp, durationInSeconds = duration, streamId = $"br_{timestamp}" };
        }

        [SetUp]
        public void SetUp() {
            metadata = new Metadata {
                framesPerSecond = 30,
                firstFrameTimestamp = 0f,
                clipLengthInSeconds = 10f,
                lastFrameTimestamp = 10f
            };
        }

        // ---------------------------------------------------------------
        // GetAnnotationTimestamps
        // ---------------------------------------------------------------

        [Test]
        public void GetAnnotationTimestamps_Empty_ReturnsEmptyList() {
            var timestamps = MetadataUtils.GetAnnotationTimestamps(metadata);
            Assert.IsEmpty(timestamps);
        }

        [Test]
        public void GetAnnotationTimestamps_MergesAndSortsAllTypes() {
            metadata.Voiceovers.Add(Voiceover(5f, 1f));
            metadata.BranchingRecordings.Add(BranchingRec(2f, 1f));
            metadata.bookmarks.Add(new Bookmark { timestamp = 8f });
            metadata.bookmarks.Add(new Bookmark { timestamp = 1f });

            var timestamps = MetadataUtils.GetAnnotationTimestamps(metadata);

            Assert.AreEqual(new List<float> { 1f, 2f, 5f, 8f }, timestamps);
        }

        // ---------------------------------------------------------------
        // TryFindAnnotationTimestamp — forward
        // ---------------------------------------------------------------

        [Test]
        public void Forward_NoAnnotations_JumpsToClipEnd() {
            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 0f, true, out var time);

            Assert.IsTrue(found);
            Assert.AreEqual(metadata.clipLengthInSeconds, time);
        }

        [Test]
        public void Forward_FindsNextAnnotation() {
            metadata.bookmarks.Add(new Bookmark { timestamp = 3f });
            metadata.bookmarks.Add(new Bookmark { timestamp = 7f });

            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 1f, true, out var time);

            Assert.IsTrue(found);
            Assert.AreEqual(3f, time);
        }

        [Test]
        public void Forward_SkipsAnnotationAtExactCurrentTime() {
            metadata.bookmarks.Add(new Bookmark { timestamp = 3f });
            metadata.bookmarks.Add(new Bookmark { timestamp = 7f });

            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 3f, true, out var time);

            Assert.IsTrue(found);
            Assert.AreEqual(7f, time);
        }

        [Test]
        public void Forward_PastLastAnnotation_JumpsToClipEnd() {
            metadata.bookmarks.Add(new Bookmark { timestamp = 3f });

            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 5f, true, out var time);

            Assert.IsTrue(found);
            Assert.AreEqual(metadata.clipLengthInSeconds, time);
        }

        [Test]
        public void Forward_AtClipEnd_ReturnsFalse() {
            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 10f, true, out _);

            Assert.IsFalse(found);
        }

        [Test]
        public void Forward_VoiceoverExtendsClipLength_JumpsToExtendedEnd() {
            metadata.Voiceovers.Add(Voiceover(9f, 3f)); // ends at 12

            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 9.001f, true, out var time);

            Assert.IsTrue(found);
            Assert.AreEqual(12f, time);
        }

        // ---------------------------------------------------------------
        // TryFindAnnotationTimestamp — backward
        // ---------------------------------------------------------------

        [Test]
        public void Backward_NoAnnotations_JumpsToClipStart() {
            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 5f, false, out var time);

            Assert.IsTrue(found);
            Assert.AreEqual(metadata.firstFrameTimestamp, time);
        }

        [Test]
        public void Backward_FindsPreviousAnnotation() {
            metadata.bookmarks.Add(new Bookmark { timestamp = 3f });
            metadata.bookmarks.Add(new Bookmark { timestamp = 7f });

            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 5f, false, out var time);

            Assert.IsTrue(found);
            Assert.AreEqual(3f, time);
        }

        [Test]
        public void Backward_AtExactAnnotationTime_FindsPreviousOne() {
            metadata.bookmarks.Add(new Bookmark { timestamp = 3f });
            metadata.bookmarks.Add(new Bookmark { timestamp = 7f });

            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 7f, false, out var time);

            Assert.IsTrue(found);
            Assert.AreEqual(3f, time);
        }

        [Test]
        public void Backward_BeforeFirstAnnotation_JumpsToClipStart() {
            metadata.bookmarks.Add(new Bookmark { timestamp = 5f });

            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 3f, false, out var time);

            Assert.IsTrue(found);
            Assert.AreEqual(metadata.firstFrameTimestamp, time);
        }

        [Test]
        public void Backward_AtClipStart_ReturnsFalse() {
            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 0f, false, out _);

            Assert.IsFalse(found);
        }

        // ---------------------------------------------------------------
        // Edge case: annotation at time 0
        // ---------------------------------------------------------------

        [Test]
        public void Forward_AnnotationAtTimeZero_FoundFromStart() {
            metadata.bookmarks.Add(new Bookmark { timestamp = 0f });
            metadata.bookmarks.Add(new Bookmark { timestamp = 5f });

            // Simulate JumpToNextAnnotation's epsilon logic: at time 0, search from -epsilon
            const float epsilon = 0.001f;
            float searchStart = -epsilon;

            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, searchStart, true, out var time);

            Assert.IsTrue(found);
            Assert.AreEqual(0f, time);
        }

        [Test]
        public void Backward_AnnotationAtTimeZero_FoundFromLater() {
            metadata.bookmarks.Add(new Bookmark { timestamp = 0f });

            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 3f, false, out var time);

            Assert.IsTrue(found);
            Assert.AreEqual(0f, time);
        }

        [Test]
        public void Backward_AtAnnotationTimeZero_FallsBackToClipStart() {
            metadata.bookmarks.Add(new Bookmark { timestamp = 0f });

            // LowerBound(timestamps, 0) returns 0, index - 1 = -1, so no annotation found.
            // Falls back to clip start, but firstFrameTimestamp is 0 and current is 0, so returns false.
            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 0f, false, out _);

            Assert.IsFalse(found);
        }

        // ---------------------------------------------------------------
        // Edge case: non-zero firstFrameTimestamp
        // ---------------------------------------------------------------

        [Test]
        public void Backward_NonZeroFirstFrame_FallsBackToFirstFrame() {
            metadata.firstFrameTimestamp = 0.5f;

            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 3f, false, out var time);

            Assert.IsTrue(found);
            Assert.AreEqual(0.5f, time);
        }

        // ---------------------------------------------------------------
        // Edge case: single annotation
        // ---------------------------------------------------------------

        [Test]
        public void Forward_SingleAnnotation_ThenClipEnd() {
            metadata.bookmarks.Add(new Bookmark { timestamp = 5f });

            var found1 = MetadataUtils.TryFindAnnotationTimestamp(metadata, 2f, true, out var time1);
            Assert.IsTrue(found1);
            Assert.AreEqual(5f, time1);

            var found2 = MetadataUtils.TryFindAnnotationTimestamp(metadata, 5f, true, out var time2);
            Assert.IsTrue(found2);
            Assert.AreEqual(metadata.clipLengthInSeconds, time2);
        }

        [Test]
        public void Backward_SingleAnnotation_ThenClipStart() {
            metadata.bookmarks.Add(new Bookmark { timestamp = 5f });

            var found1 = MetadataUtils.TryFindAnnotationTimestamp(metadata, 8f, false, out var time1);
            Assert.IsTrue(found1);
            Assert.AreEqual(5f, time1);

            var found2 = MetadataUtils.TryFindAnnotationTimestamp(metadata, 5f, false, out var time2);
            Assert.IsTrue(found2);
            Assert.AreEqual(metadata.firstFrameTimestamp, time2);
        }

        // ---------------------------------------------------------------
        // Mixed annotation types
        // ---------------------------------------------------------------

        [Test]
        public void Forward_MixedTypes_NavigatesInOrder() {
            metadata.Voiceovers.Add(Voiceover(2f, 1f));
            metadata.BranchingRecordings.Add(BranchingRec(4f, 2f));
            metadata.bookmarks.Add(new Bookmark { timestamp = 6f });

            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 0f, true, out var time);
            Assert.IsTrue(found);
            Assert.AreEqual(2f, time);

            found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 2f, true, out time);
            Assert.IsTrue(found);
            Assert.AreEqual(4f, time);

            found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 4f, true, out time);
            Assert.IsTrue(found);
            Assert.AreEqual(6f, time);

            found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 6f, true, out time);
            Assert.IsTrue(found);
            Assert.AreEqual(metadata.clipLengthInSeconds, time);
        }

        // ---------------------------------------------------------------
        // Realistic navigation with frame offsets (simulates full jump logic)
        // ---------------------------------------------------------------

        /// <summary>
        /// Simulates JumpToNextAnnotation search-start adjustment.
        /// See AnnotationHelper.JumpToNextAnnotation.
        /// </summary>
        private static float NextSearchStart(float currentTimestamp) {
            const float epsilon = 0.001f;
            return currentTimestamp < 0.00001f ? -epsilon : currentTimestamp + epsilon;
        }

        /// <summary>
        /// Simulates JumpToPreviousAnnotation search-start adjustment.
        /// See AnnotationHelper.JumpToPreviousAnnotation.
        /// </summary>
        private static float PrevSearchStart(float currentTimestamp, int fps) {
            var frameDuration = fps > 0 ? 1.5f / fps : 0.06f;
            return currentTimestamp - frameDuration;
        }

        /// <summary>
        /// Simulates the frame-offset that JumpToAnnotation applies after finding a target.
        /// Returns the effective "landed" timestamp. See AnnotationHelper.JumpToAnnotation.
        /// </summary>
        private static float LandedTimestamp(float targetTimestamp, bool forward, int fps, float clipLength) {
            var normalizedTarget = LandedNormalizedTime(targetTimestamp, forward, fps, clipLength);
            return normalizedTarget * clipLength;
        }

        /// <summary>
        /// Returns the normalized time (0–1) that JumpToAnnotation would pass to replayManager.JumpToTime.
        /// </summary>
        private static float LandedNormalizedTime(float targetTimestamp, bool forward, int fps, float clipLength) {
            var frameDuration = fps > 0 ? 1.1f / fps : 0.05f;
            if(!forward) frameDuration = -frameDuration;
            return targetTimestamp / clipLength + frameDuration / clipLength;
        }

        [Test]
        public void SingleVoiceover_ForwardTwice_BackOnce_ForwardOnce_LandsOnClipEnd() {
            metadata.Voiceovers.Add(Voiceover(5f, 2f));
            var fps = metadata.framesPerSecond;           // 30
            var clipLength = metadata.clipLengthInSeconds; // 10

            // Start at time 0
            var currentTime = 0f;

            // Jump next (1st): should find voiceover at 5
            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, NextSearchStart(currentTime), true, out var target);
            Assert.IsTrue(found, "1st forward: should find voiceover");
            Assert.AreEqual(5f, target, "1st forward: target should be voiceover at 5");
            currentTime = LandedTimestamp(target, true, fps, clipLength);

            // Jump next (2nd): should reach clip end
            found = MetadataUtils.TryFindAnnotationTimestamp(metadata, NextSearchStart(currentTime), true, out target);
            Assert.IsTrue(found, "2nd forward: should find clip end");
            Assert.AreEqual(clipLength, target, "2nd forward: target should be clip end");
            currentTime = LandedTimestamp(target, true, fps, clipLength);

            // Jump back (1st): should find voiceover at 5
            found = MetadataUtils.TryFindAnnotationTimestamp(metadata, PrevSearchStart(currentTime, fps), false, out target);
            Assert.IsTrue(found, "1st backward: should find voiceover");
            Assert.AreEqual(5f, target, "1st backward: target should be voiceover at 5");
            currentTime = LandedTimestamp(target, false, fps, clipLength);

            // Jump next (1st after back): should reach clip end, not voiceover again
            found = MetadataUtils.TryFindAnnotationTimestamp(metadata, NextSearchStart(currentTime), true, out target);
            Assert.IsTrue(found, "forward after back: should find target");
            Assert.AreEqual(clipLength, target, "forward after back: should land on clip end, not revisit voiceover");
        }

        [Test]
        public void JumpToClipEnd_TimelineShowsOne() {
            metadata.bookmarks.Add(new Bookmark { timestamp = 5f });
            var fps = metadata.framesPerSecond;
            var clipLength = metadata.clipLengthInSeconds;

            // Navigate past the bookmark so TryFind falls back to clip end
            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 6f, true, out var target);
            Assert.IsTrue(found);
            Assert.AreEqual(clipLength, target);

            // The normalized time passed to JumpToTime should be exactly 1
            var normalizedTime = LandedNormalizedTime(target, true, fps, clipLength);
            Assert.AreEqual(1f, normalizedTime, "Timeline should show 1 at clip end");
        }

        [Test]
        public void JumpToClipStart_TimelineShowsZero() {
            metadata.bookmarks.Add(new Bookmark { timestamp = 5f });
            var fps = metadata.framesPerSecond;
            var clipLength = metadata.clipLengthInSeconds;

            // Navigate before the bookmark so TryFind falls back to clip start
            var found = MetadataUtils.TryFindAnnotationTimestamp(metadata, 3f, false, out var target);
            Assert.IsTrue(found);
            Assert.AreEqual(metadata.firstFrameTimestamp, target);

            // The normalized time passed to JumpToTime should be exactly 0
            var normalizedTime = LandedNormalizedTime(target, false, fps, clipLength);
            Assert.AreEqual(0f, normalizedTime, "Timeline should show 0 at clip start");
        }

        // ---------------------------------------------------------------
        // Full cycle: forward through all, then backward through all
        // ---------------------------------------------------------------

        [Test]
        public void FullCycle_ForwardThenBackward() {
            metadata.bookmarks.Add(new Bookmark { timestamp = 2f });
            metadata.bookmarks.Add(new Bookmark { timestamp = 5f });
            metadata.bookmarks.Add(new Bookmark { timestamp = 8f });

            // Forward: start -> 2 -> 5 -> 8 -> end
            Assert.IsTrue(MetadataUtils.TryFindAnnotationTimestamp(metadata, 0f, true, out var t));
            Assert.AreEqual(2f, t);
            Assert.IsTrue(MetadataUtils.TryFindAnnotationTimestamp(metadata, 2f, true, out t));
            Assert.AreEqual(5f, t);
            Assert.IsTrue(MetadataUtils.TryFindAnnotationTimestamp(metadata, 5f, true, out t));
            Assert.AreEqual(8f, t);
            Assert.IsTrue(MetadataUtils.TryFindAnnotationTimestamp(metadata, 8f, true, out t));
            Assert.AreEqual(10f, t);
            Assert.IsFalse(MetadataUtils.TryFindAnnotationTimestamp(metadata, 10f, true, out _));

            // Backward: end -> 8 -> 5 -> 2 -> start
            Assert.IsTrue(MetadataUtils.TryFindAnnotationTimestamp(metadata, 10f, false, out t));
            Assert.AreEqual(8f, t);
            Assert.IsTrue(MetadataUtils.TryFindAnnotationTimestamp(metadata, 8f, false, out t));
            Assert.AreEqual(5f, t);
            Assert.IsTrue(MetadataUtils.TryFindAnnotationTimestamp(metadata, 5f, false, out t));
            Assert.AreEqual(2f, t);
            Assert.IsTrue(MetadataUtils.TryFindAnnotationTimestamp(metadata, 2f, false, out t));
            Assert.AreEqual(0f, t);
            Assert.IsFalse(MetadataUtils.TryFindAnnotationTimestamp(metadata, 0f, false, out _));
        }
    }
}
