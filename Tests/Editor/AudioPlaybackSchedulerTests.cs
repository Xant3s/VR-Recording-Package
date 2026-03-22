using System.Collections.Generic;
using NUnit.Framework;
using VRRecorder.AudioRecording;
using static VRRecorder.AudioRecording.AudioPlaybackScheduler;

// AI-Generated
namespace VRRecorder.Tests {
    [TestFixture]
    public class AudioPlaybackSchedulerTests {
        private AudioPlaybackScheduler scheduler;

        private static AudioRecordingInfo Rec(string id, float timestamp, float duration, int sampleRate = 48000) {
            return new AudioRecordingInfo {
                streamId = id,
                timestamp = timestamp,
                durationInSeconds = duration,
                sampleRate = sampleRate
            };
        }

        [SetUp]
        public void SetUp() {
            scheduler = new AudioPlaybackScheduler();
        }

        // ---------------------------------------------------------------
        // EvaluateStartReplay
        // ---------------------------------------------------------------

        [Test]
        public void StartReplay_NullRecordings_ReturnsNone() {
            var d = scheduler.EvaluateStartReplay(0f, null);
            Assert.AreEqual(ActionType.None, d.action);
        }

        [Test]
        public void StartReplay_EmptyRecordings_ReturnsNone() {
            var d = scheduler.EvaluateStartReplay(0f, new List<AudioRecordingInfo>());
            Assert.AreEqual(ActionType.None, d.action);
        }

        [Test]
        public void StartReplay_TimeWithinRecording_Plays() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 0f, 5f) };
            var d = scheduler.EvaluateStartReplay(2f, recs);

            Assert.AreEqual(ActionType.Play, d.action);
            Assert.AreEqual("a", d.streamId);
            Assert.AreEqual(5f, d.duration);
            Assert.AreEqual(2f, d.seekTime, 0.001f);
        }

        [Test]
        public void StartReplay_TimeBeforeRecording_Defers() {
            // Audio starts at 2.7s (e.g. mic init delay), replay starts at 0
            var recs = new List<AudioRecordingInfo> { Rec("a", 2.7f, 4f) };
            var d = scheduler.EvaluateStartReplay(0f, recs);

            Assert.AreEqual(ActionType.Defer, d.action);
            Assert.IsTrue(scheduler.HasPendingStart);
        }

        [Test]
        public void StartReplay_TimePastAllRecordings_ReturnsNone() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 0f, 3f) };
            var d = scheduler.EvaluateStartReplay(5f, recs);

            Assert.AreEqual(ActionType.None, d.action);
            Assert.IsFalse(scheduler.HasPendingStart);
        }

        [Test]
        public void StartReplay_TimeAtExactStart_Plays() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 1f, 4f) };
            var d = scheduler.EvaluateStartReplay(1f, recs);

            Assert.AreEqual(ActionType.Play, d.action);
            Assert.AreEqual(0f, d.seekTime, 0.001f);
        }

        [Test]
        public void StartReplay_TimeAtExactEnd_ReturnsNone() {
            // strict < on end time, so time == end is outside
            var recs = new List<AudioRecordingInfo> { Rec("a", 0f, 5f) };
            var d = scheduler.EvaluateStartReplay(5f, recs);

            Assert.AreEqual(ActionType.None, d.action);
        }

        // ---------------------------------------------------------------
        // EvaluateFrame (deferred start)
        // ---------------------------------------------------------------

        [Test]
        public void EvaluateFrame_NoPending_ReturnsNone() {
            var d = scheduler.EvaluateFrame(5f);
            Assert.AreEqual(ActionType.None, d.action);
        }

        [Test]
        public void EvaluateFrame_PendingNotReady_ReturnsNone() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 2.7f, 4f) };
            scheduler.EvaluateStartReplay(0f, recs); // defers

            var d = scheduler.EvaluateFrame(1.0f);
            Assert.AreEqual(ActionType.None, d.action);
            Assert.IsTrue(scheduler.HasPendingStart);
        }

        [Test]
        public void EvaluateFrame_PendingReady_PlaysWithCorrectSeek() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 2.7f, 4f) };
            scheduler.EvaluateStartReplay(0f, recs); // defers

            // Time reaches the audio's timestamp
            var d = scheduler.EvaluateFrame(2.75f);
            Assert.AreEqual(ActionType.Play, d.action);
            Assert.AreEqual("a", d.streamId);
            Assert.AreEqual(4f, d.duration);
            Assert.AreEqual(0.05f, d.seekTime, 0.001f);
            Assert.IsFalse(scheduler.HasPendingStart);
        }

        [Test]
        public void EvaluateFrame_PendingExactTimestamp_PlaysWithZeroSeek() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 2.0f, 4f) };
            scheduler.EvaluateStartReplay(0f, recs);

            var d = scheduler.EvaluateFrame(2.0f);
            Assert.AreEqual(ActionType.Play, d.action);
            Assert.AreEqual(0f, d.seekTime, 0.001f);
        }

        [Test]
        public void EvaluateFrame_AfterPlay_SubsequentCallsReturnNone() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 1f, 3f) };
            scheduler.EvaluateStartReplay(0f, recs);
            scheduler.EvaluateFrame(1.5f); // triggers play

            var d = scheduler.EvaluateFrame(2f);
            Assert.AreEqual(ActionType.None, d.action);
        }

        // ---------------------------------------------------------------
        // EvaluateJump
        // ---------------------------------------------------------------

        [Test]
        public void EvaluateJump_NullRecordings_Stops() {
            var d = scheduler.EvaluateJump(3f, null);
            Assert.AreEqual(ActionType.Stop, d.action);
        }

        [Test]
        public void EvaluateJump_IntoRecording_Plays() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 0f, 5f) };
            var d = scheduler.EvaluateJump(3f, recs);

            Assert.AreEqual(ActionType.Play, d.action);
            Assert.AreEqual(3f, d.seekTime, 0.001f);
        }

        [Test]
        public void EvaluateJump_BeforeRecordingStart_Defers() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 2.7f, 4f) };
            var d = scheduler.EvaluateJump(1f, recs);

            Assert.AreEqual(ActionType.Defer, d.action);
            Assert.IsTrue(scheduler.HasPendingStart);
        }

        [Test]
        public void EvaluateJump_PastRecordingEnd_Stops() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 0f, 3f) };
            var d = scheduler.EvaluateJump(5f, recs);

            Assert.AreEqual(ActionType.Stop, d.action);
            Assert.IsFalse(scheduler.HasPendingStart);
        }

        [Test]
        public void EvaluateJump_ClearsPreviousPending() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 2f, 4f) };
            scheduler.EvaluateStartReplay(0f, recs); // defers
            Assert.IsTrue(scheduler.HasPendingStart);

            // Jump past the recording — should clear pending and stop
            scheduler.EvaluateJump(10f, recs);
            Assert.IsFalse(scheduler.HasPendingStart);
        }

        // ---------------------------------------------------------------
        // Multiple audio recordings
        // ---------------------------------------------------------------

        [Test]
        public void StartReplay_PicksCorrectRecordingFromMultiple() {
            var recs = new List<AudioRecordingInfo> {
                Rec("a", 0f, 3f),
                Rec("b", 4f, 3f),
                Rec("c", 8f, 2f)
            };

            var d = scheduler.EvaluateStartReplay(5f, recs);
            Assert.AreEqual(ActionType.Play, d.action);
            Assert.AreEqual("b", d.streamId);
            Assert.AreEqual(1f, d.seekTime, 0.001f);
        }

        [Test]
        public void Jump_IntoGapBetweenRecordings_Stops() {
            var recs = new List<AudioRecordingInfo> {
                Rec("a", 0f, 2f),
                Rec("b", 5f, 3f)
            };

            var d = scheduler.EvaluateJump(3f, recs);
            Assert.AreEqual(ActionType.Stop, d.action);
        }

        // ---------------------------------------------------------------
        // Scenario: first play vs. post-branching (the bug we fixed)
        // ---------------------------------------------------------------

        [Test]
        public void FirstPlayAndPostBranching_BothEndAtSameTime() {
            // Audio recorded starting at t=2.735, duration 4.020
            var recs = new List<AudioRecordingInfo> { Rec("mic", 2.735f, 4.020f) };
            var expectedEndTime = 2.735f + 4.020f; // 6.755

            // First play at time 0 — defers
            var d1 = scheduler.EvaluateStartReplay(0f, recs);
            Assert.AreEqual(ActionType.Defer, d1.action);

            // Frame tick at 2.735 — triggers play
            var d2 = scheduler.EvaluateFrame(2.735f);
            Assert.AreEqual(ActionType.Play, d2.action);
            Assert.AreEqual(0f, d2.seekTime, 0.001f);
            var firstPlayEndTime = 2.735f + ComputeClipDuration(d2.duration, d2.seekTime);
            Assert.AreEqual(expectedEndTime, firstPlayEndTime, 0.001f);

            // Post-branching: play from time 4.167
            scheduler.Reset();
            var d3 = scheduler.EvaluateStartReplay(4.167f, recs);
            Assert.AreEqual(ActionType.Play, d3.action);
            Assert.AreEqual(1.432f, d3.seekTime, 0.001f);
            var branchEndTime = 4.167f + ComputeClipDuration(d3.duration, d3.seekTime);
            Assert.AreEqual(expectedEndTime, branchEndTime, 0.001f);
        }

        // ---------------------------------------------------------------
        // ComputeClipDuration
        // ---------------------------------------------------------------

        [Test]
        public void ClipDuration_NoSeek_EqualsDuration() {
            Assert.AreEqual(4f, ComputeClipDuration(4f, 0f), 0.001f);
        }

        [Test]
        public void ClipDuration_WithSeek_ReducesBySeekTime() {
            Assert.AreEqual(2.5f, ComputeClipDuration(4f, 1.5f), 0.001f);
        }

        [Test]
        public void ClipDuration_SeekPastEnd_ClampsToZero() {
            Assert.AreEqual(0f, ComputeClipDuration(3f, 5f), 0.001f);
        }

        // ---------------------------------------------------------------
        // Reset
        // ---------------------------------------------------------------

        [Test]
        public void Reset_ClearsPending() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 2f, 4f) };
            scheduler.EvaluateStartReplay(0f, recs);
            Assert.IsTrue(scheduler.HasPendingStart);

            scheduler.Reset();
            Assert.IsFalse(scheduler.HasPendingStart);
        }

        // ---------------------------------------------------------------
        // Edge cases
        // ---------------------------------------------------------------

        [Test]
        public void StartReplay_ZeroTimestampRecording_PlaysImmediately() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 0f, 5f) };
            var d = scheduler.EvaluateStartReplay(0f, recs);

            Assert.AreEqual(ActionType.Play, d.action);
            Assert.AreEqual(0f, d.seekTime, 0.001f);
        }

        [Test]
        public void StartReplay_SmallTimestampOffset_Defers() {
            // Typical mic init: timestamp slightly > 0 (e.g. 0.1s)
            var recs = new List<AudioRecordingInfo> { Rec("a", 0.1f, 5f) };
            var d = scheduler.EvaluateStartReplay(0f, recs);

            Assert.AreEqual(ActionType.Defer, d.action);
        }

        [Test]
        public void EvaluateFrame_DeferThenPlay_PreservesSampleRate() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 1f, 3f, 44100) };
            scheduler.EvaluateStartReplay(0f, recs);

            var d = scheduler.EvaluateFrame(1.5f);
            Assert.AreEqual(44100, d.sampleRate);
        }

        [Test]
        public void EvaluateJump_ToZero_DefersIfTimestampPositive() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 0.5f, 4f) };
            var d = scheduler.EvaluateJump(0f, recs);

            Assert.AreEqual(ActionType.Defer, d.action);
            Assert.IsTrue(scheduler.HasPendingStart);
        }

        [Test]
        public void EvaluateJump_ToZero_PlaysIfTimestampZero() {
            var recs = new List<AudioRecordingInfo> { Rec("a", 0f, 4f) };
            var d = scheduler.EvaluateJump(0f, recs);

            Assert.AreEqual(ActionType.Play, d.action);
            Assert.AreEqual(0f, d.seekTime, 0.001f);
        }

        // ---------------------------------------------------------------
        // Helper
        // ---------------------------------------------------------------

        private static float ComputeClipDuration(float duration, float seekTime) {
            return AudioPlaybackScheduler.ComputeClipDuration(duration, seekTime);
        }
    }
}
