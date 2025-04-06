using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using VRRecorder.AudioRecording;

namespace VRRecorder {
    public class CommentaryModeManager : MonoBehaviour {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private AudioRecorder audioRecorder;
        [SerializeField] private HandRecorder handRecorder;
        [SerializeField] private AudioSource replayAudioSource;
        [SerializeField] private InputActionProperty recordButton;
        [SerializeField] private ActionBasedController[] XRInteractionControllers;
        private const int framesPerSecond = 30;
        private FixedFrameTime fixedFrameTime;
        private bool allowRecording;

        public bool IsRecording { get; private set; }


        private void Awake() {
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(handRecorder.RecordFrame);
            handRecorder.framesPerSecond = framesPerSecond;
            handRecorder.Init(audioRecorder);
        }

        private void Start() {
            replayManager.OnReplayStart.AddListener(EnableCommentaryMode);
            replayManager.OnReplayPaused.AddListener(DisableCommentaryMode);
            replayManager.OnReplayFinished.AddListener(DisableCommentaryMode);

            recordButton.action.Enable();
            recordButton.action.performed += _ => ToggleRecording();
        }

        private void Update() {
            if(!IsRecording) return;
            fixedFrameTime.Update();
        }

        private void EnableCommentaryMode() {
            allowRecording = true;
            foreach(var controller in XRInteractionControllers) {
                controller.enableInputActions = false;
            }
        }

        private void DisableCommentaryMode() {
            allowRecording = false;
            foreach(var controller in XRInteractionControllers) {
                controller.enableInputActions = true;
            }
        }

        private void ToggleRecording() {
            if(!allowRecording) return;
            IsRecording = !IsRecording;
            if(IsRecording) {
                replayAudioSource.mute = true;
                audioRecorder.allowAudioRecording = true;
                handRecorder.StartRecording();
                audioRecorder.StartRecording();
            }
            else {
                handRecorder.StopRecording();   // Also stops audio recording.
                replayAudioSource.mute = false;
                // TODO: link commentary motion data to the replay.
                // TODO: remap start time to replay
            }
        }
    }
}