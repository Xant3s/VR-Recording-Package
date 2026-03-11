using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Core;
using UnityEngine;
using VRRecorder.AudioRecording;

namespace VRRecorder.Core {
    public enum OverwriteResolution {
        OverwriteExisting,
        KeepExisting
    }

    public class RecordManager : MonoBehaviour {
        public SavegameManagerAdapter savegameManager;

        public RecordingConfiguration RecordingConfiguration => currentStrategy?.Configuration ?? RecordingConfiguration.Default;

        private const int framesPerSecond = RecordingConfiguration.framesPerSecond;
        private GlobalStateMachine globalStateMachine;
        private List<Recorder> allRecorders = new();
        private readonly List<Recorder> activeRecorders = new();
        private FixedFrameTime fixedFrameTime;
        private RecordingSession currentSession;
        private IRecordingStrategy currentStrategy;

        
        private void Awake() {
            globalStateMachine = FindObjectOfType<GlobalStateMachine>();
            allRecorders = GetComponentsInChildren<Recorder>(true).ToList();
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(RecordFrame);
        }

        private void Start() {
            UpdateActiveRecorders(RecordingConfiguration.Default);
        }

        private void Update() {
            if(!globalStateMachine.IsRecording) return;
            fixedFrameTime.Update();
        }

        public void ToggleAudioRecording() {
            if(currentStrategy == null) return;

            var config = currentStrategy.Configuration;
            config.recordAudio = !config.recordAudio;
            UpdateActiveRecorders(config);

            var audioRecorder = allRecorders.OfType<AudioRecorder>().FirstOrDefault();
            if(audioRecorder == null) return;

            if(config.recordAudio && currentSession != null)
                audioRecorder.StartRecording(currentSession.Metadata, currentSession.Writer, currentSession.Metadata.lastFrameTimestamp);
            else if(currentSession != null)
                audioRecorder.StopRecording(currentSession.Metadata);
        }

        public void StartRecording(IRecordingStrategy strategy, float startTimestamp = 0) {
            currentStrategy = strategy;
            UpdateActiveRecorders(strategy.Configuration);

            var (filePath, writer) = strategy.SetupWriter();
            currentSession = new RecordingSession(filePath, writer, startTimestamp, framesPerSecond);

            if(savegameManager) currentSession.Metadata.savegameId = savegameManager.CreateSavegame();

            foreach(var recorder in activeRecorders) {
                recorder.StartRecording(currentSession.Metadata, currentSession.Writer);
            }
        }

        private void RecordFrame() {
            currentSession?.RecordFrame(activeRecorders);
        }

        public async Task StopRecording() {
            if(currentSession == null) return;

            await currentSession.StopAsync(activeRecorders);
            await currentStrategy.Finalize(currentSession);

            currentSession = null;
            currentStrategy = null;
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
