using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using VRRecorder.AudioRecording;
using VRRecorder.Core;
using VRRecorder.VoiceoverMode;

namespace VRRecorder.Utils {
    public class AudioDiagnosticLogger : MonoBehaviour {
        [Tooltip("How often (in seconds) to write a row to the log.")]
        [SerializeField] private float sampleIntervalSeconds = 0.25f;

        [Header("References (auto-found if null)")]
        [SerializeField] private ReplayManager replayManager;

        private AudioReplay audioReplay;
        private VoiceoverReplay voiceoverReplay;
        private ReplayModeManager replayModeManager;

        private static StreamWriter sharedWriter;
        private StreamWriter writer;
        private float nextSampleTime;
        private string lastGlobalState;
        private bool lastPrimaryPlaying;
        private bool lastPrimaryMuted;
        private bool lastVoiceoverPlaying;
        private bool lastVoiceoverMuted;
        private string lastVoiceoverStreamId;
        private StringBuilder eventBuffer = new();

        private void Awake() {
            if(replayManager == null) replayManager = FindObjectOfType<ReplayManager>();
            audioReplay = FindObjectOfType<AudioReplay>();
            voiceoverReplay = FindObjectOfType<VoiceoverReplay>();
            replayModeManager = FindObjectOfType<ReplayModeManager>();

            if(sharedWriter == null) {
                var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
                var deviceName = SystemInfo.deviceName.Replace(" ", "_");
                var directory = FileUtils.GetPerfLogPath();
                FileUtils.EnsureDirectoryExists(directory);
                var path = Path.Combine(directory, $"audiodiag_{deviceName}_{timestamp}.csv");
                sharedWriter = new StreamWriter(path, false, Encoding.UTF8);
                sharedWriter.WriteLine(
                    "Time,GlobalState,ReplayTime_s,ReplayTimeNorm," +
                    "Pri_Playing,Pri_Muted,Pri_TimeSamples,Pri_ClipLen_s,Pri_SetUp,Pri_Ready,Pri_Underruns,Pri_ChunksRcvd,Pri_ChunksExp,Pri_ClipDur," +
                    "Vo_Playing,Vo_Muted,Vo_TimeSamples,Vo_ClipLen_s,Vo_SetUp,Vo_Ready,Vo_Underruns,Vo_ChunksRcvd,Vo_ChunksExp,Vo_ClipDur,Vo_StreamId," +
                    "Events"
                );
                sharedWriter.Flush();
            }
            writer = sharedWriter;
            AppendEvent("SceneAwake");
            nextSampleTime = Time.unscaledTime;
        }

        private void OnDestroy() {
            writer = null;
        }

        private void Update() {
            DetectEvents();

            if(Time.unscaledTime < nextSampleTime) return;
            nextSampleTime = Time.unscaledTime + sampleIntervalSeconds;
            WriteSample();
        }

        private void DetectEvents() {
            var state = GlobalStateMachine.Instance != null ? GlobalStateMachine.Instance.State.ToString() : "?";
            if(state != lastGlobalState) {
                AppendEvent($"StateChange:{lastGlobalState}->{state}");
                lastGlobalState = state;
            }

            var priSrc = audioReplay != null ? audioReplay.AudioSourceRef : null;
            if(priSrc != null) {
                if(priSrc.isPlaying != lastPrimaryPlaying) {
                    AppendEvent(priSrc.isPlaying ? "Pri_Started" : "Pri_Stopped");
                    lastPrimaryPlaying = priSrc.isPlaying;
                }
                if(priSrc.mute != lastPrimaryMuted) {
                    AppendEvent(priSrc.mute ? "Pri_Muted" : "Pri_Unmuted");
                    lastPrimaryMuted = priSrc.mute;
                }
            }

            var voSrc = voiceoverReplay != null ? voiceoverReplay.AudioSourceRef : null;
            if(voSrc != null) {
                if(voSrc.isPlaying != lastVoiceoverPlaying) {
                    AppendEvent(voSrc.isPlaying ? "Vo_Started" : "Vo_Stopped");
                    lastVoiceoverPlaying = voSrc.isPlaying;
                }
                if(voSrc.mute != lastVoiceoverMuted) {
                    AppendEvent(voSrc.mute ? "Vo_Muted" : "Vo_Unmuted");
                    lastVoiceoverMuted = voSrc.mute;
                }
            }

            var voStreamId = voiceoverReplay != null ? voiceoverReplay.LoadedVoiceoverStreamId : null;
            if(voStreamId != lastVoiceoverStreamId) {
                AppendEvent(voStreamId != null ? $"Vo_Loaded:{voStreamId}" : "Vo_Unloaded");
                lastVoiceoverStreamId = voStreamId;
            }
        }

        private void WriteSample() {
            if(writer == null) return;

            var ci = CultureInfo.InvariantCulture;
            var state = GlobalStateMachine.Instance != null ? GlobalStateMachine.Instance.State.ToString() : "Unknown";
            var replayTime = replayManager != null ? replayManager.ReplayTimeInSeconds : 0f;
            var replayNorm = replayManager != null ? replayManager.NormalizedReplayTime : 0f;

            // Primary audio
            var priSrc = audioReplay != null ? audioReplay.AudioSourceRef : null;
            var priPlayback = audioReplay != null ? audioReplay.Playback : null;
            var priPlaying = priSrc != null && priSrc.isPlaying;
            var priMuted = priSrc != null && priSrc.mute;
            var priTimeSamples = priSrc != null ? priSrc.timeSamples : 0;
            var priClipLen = priSrc != null && priSrc.clip != null ? priSrc.clip.length : 0f;
            var priSetUp = priPlayback != null && priPlayback.IsSetUp;
            var priReady = priPlayback != null && priPlayback.IsReady;
            var priUnderruns = priPlayback?.UnderrunCount ?? 0;
            var priChunksRcvd = priPlayback?.ReceivedChunks ?? 0;
            var priChunksExp = priPlayback?.ExpectedChunks ?? 0;
            var priClipDur = priPlayback?.ClipDuration ?? 0f;

            // Voiceover audio
            var voSrc = voiceoverReplay != null ? voiceoverReplay.AudioSourceRef : null;
            var voPlayback = voiceoverReplay != null ? voiceoverReplay.VoiceoverPlayback : null;
            var voPlaying = voSrc != null && voSrc.isPlaying;
            var voMuted = voSrc != null && voSrc.mute;
            var voTimeSamples = voSrc != null ? voSrc.timeSamples : 0;
            var voClipLen = voSrc != null && voSrc.clip != null ? voSrc.clip.length : 0f;
            var voSetUp = voPlayback != null && voPlayback.IsSetUp;
            var voReady = voPlayback != null && voPlayback.IsReady;
            var voUnderruns = voPlayback?.UnderrunCount ?? 0;
            var voChunksRcvd = voPlayback?.ReceivedChunks ?? 0;
            var voChunksExp = voPlayback?.ExpectedChunks ?? 0;
            var voClipDur = voPlayback?.ClipDuration ?? 0f;
            var voStreamId = voiceoverReplay != null ? voiceoverReplay.LoadedVoiceoverStreamId ?? "" : "";

            var events = eventBuffer.Length > 0 ? eventBuffer.ToString() : "";
            eventBuffer.Clear();

            writer.WriteLine(string.Format(ci,
                "{0:F3},{1},{2:F3},{3:F4}," +
                "{4},{5},{6},{7:F3},{8},{9},{10},{11},{12},{13:F3}," +
                "{14},{15},{16},{17:F3},{18},{19},{20},{21},{22},{23:F3},{24}," +
                "{25}",
                Time.unscaledTime, state, replayTime, replayNorm,
                priPlaying, priMuted, priTimeSamples, priClipLen, priSetUp, priReady, priUnderruns, priChunksRcvd, priChunksExp, priClipDur,
                voPlaying, voMuted, voTimeSamples, voClipLen, voSetUp, voReady, voUnderruns, voChunksRcvd, voChunksExp, voClipDur, voStreamId,
                events
            ));
            writer.Flush();
        }

        private void AppendEvent(string evt) {
            if(eventBuffer.Length > 0) eventBuffer.Append(';');
            eventBuffer.Append(evt);

            // Also write an immediate row on events for precise timing
            WriteSample();
        }
    }
}
