using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Unity.Profiling;
using UnityEngine;
using VRRecorder.AudioRecording;
using VRRecorder.Binary;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class RecordManager : MonoBehaviour {
        internal static readonly ProfilerMarker RecordFrameMarker = new("VRRec.RecordFrame");

        public RecordingConfiguration RecordingConfiguration => currentStrategy?.Configuration ?? RecordingConfiguration.Default;
        internal StreamingRecordingWriter ActiveWriter => currentSession?.Writer;

        private GlobalStateMachine globalStateMachine;
        private List<Recorder> allRecorders = new();
        private readonly List<Recorder> activeRecorders = new();
        private FixedFrameTime fixedFrameTime;
        private RecordingSession currentSession;
        private IRecordingStrategy currentStrategy;
        private Task pendingAudioStopTask;
        private bool isStopping;

        
        private void Awake() {
            globalStateMachine = FindObjectOfType<GlobalStateMachine>();
            allRecorders = GetComponentsInChildren<Recorder>(true).ToList();
            fixedFrameTime = new FixedFrameTime(RecordingConfiguration.framesPerSecond);
            fixedFrameTime.SetCallback(RecordFrame);
        }

        private void Start() {
            UpdateActiveRecorders(RecordingConfiguration.Default);
        }

        private void Update() {
            if(globalStateMachine.IsRecording && !isStopping)
                fixedFrameTime.Update();
        }

        public async Task ToggleAudioRecording() {
            if(currentStrategy == null) return;

            var config = currentStrategy.Configuration;
            config.recordAudio = !config.recordAudio;
            UpdateActiveRecorders(config);

            var audioRecorder = allRecorders.OfType<AudioRecorder>().FirstOrDefault();
            if(audioRecorder == null) return;

            if(config.recordAudio && currentSession != null)
                audioRecorder.StartRecording(currentSession.Metadata, currentSession.Writer, currentSession.Metadata.lastFrameTimestamp);
            else if(currentSession != null) {
                pendingAudioStopTask = audioRecorder.StopRecording(currentSession.Metadata);
                await pendingAudioStopTask;
                pendingAudioStopTask = null;
            }
        }

        public async Task StartRecordingAsync(IRecordingStrategy strategy, float startTimestamp = 0) {
            currentStrategy = strategy;
            UpdateActiveRecorders(strategy.Configuration);

            var writer = await strategy.SetupWriterAsync();
            const int fps = RecordingConfiguration.framesPerSecond;
            currentSession = await Task.Run(() => new RecordingSession(writer, startTimestamp, fps));

            var savegameManager = SceneReferencesManager.Instance.savegameManager;
            if(savegameManager) {
                currentSession.Metadata.savegameId = savegameManager.CreateSavegame();
            }

            foreach(var recorder in activeRecorders) {
                recorder.StartRecording(currentSession.Metadata, currentSession.Writer);
            }
        }

        private void RecordFrame() {
            using(RecordFrameMarker.Auto()) {
                currentSession?.RecordFrame(activeRecorders);
            }
        }

        public async Task StopRecording() {
            if(currentSession == null || isStopping) return;

            isStopping = true;

            if(pendingAudioStopTask != null) await pendingAudioStopTask;
            pendingAudioStopTask = null;

            await WriteSavegameChunk();

            await currentSession.StopRecording(activeRecorders);
            await currentStrategy.Finalize(currentSession);

            currentSession = null;
            currentStrategy = null;
            isStopping = false;
        }

        private async Task WriteSavegameChunk() {
            if(currentSession == null) return;
            var savegameId = currentSession.Metadata.savegameId;
            if(string.IsNullOrEmpty(savegameId)) return;

            var savegameManager = SceneReferencesManager.Instance?.savegameManager;
            if(savegameManager == null) return;

            var bytes = await savegameManager.GetSavegameBytes(savegameId);

            if(bytes != null && bytes.Length > 0) {
                var writer = currentSession.Writer;
                await Task.Run(() => writer.AddSavegameChunk(bytes, savegameId));
            }
        }

        private void UpdateActiveRecorders(RecordingConfiguration config) {
            activeRecorders.Clear();
            foreach(var recorder in allRecorders) {
                if(ShouldRecord(recorder, config))
                    activeRecorders.Add(recorder);
            }
        }

        private static bool ShouldRecord(Recorder recorder, RecordingConfiguration config) {
            return recorder switch {
                AudioRecorder => config.recordAudio,
                Bookmarks.BookmarkRecorder => config.recordBookmarks,
                EventRecording.EventRecorder => config.recordEvents,
                GestureRecording.GestureRecorder => config.recordGestures,
                ObjectRecording.ObjectRecorder => config.recordObjects,
                _ => true
            };
        }
    }
}
