using System;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using VRRecorder.AudioRecording;
using VRRecorder.Core;
using VRRecorder.EventRecording;
using VRRecorder.GestureRecording;
using VRRecorder.ObjectRecording;
using VRRecorder.Utils;

namespace VRRecorder.Insertion {
    public class InsertionRecorder : MonoBehaviour {
        [SerializeField] private GestureRecorder gestureRecorder;
        [SerializeField] private ObjectRecorder objectRecorder;
        [SerializeField] private EventRecorder eventRecorder;
        [SerializeField] private AudioRecorder audioRecorder;
        [SerializeField] private GameObject recordingIndicator;
        [SerializeField] private Image touchIndicatorImage;
        [SerializeField] private Sprite touchEnabledSprite;
        [SerializeField] private InputActionProperty recordButton;
        [SerializeField] private ActionBasedController[] XRInteractionControllers;

        private ReplayManager replayManager;
        private RecordingIconSwitcher recordingIconSwitcher;
        private AudioSource originalAudioSource;
        private FixedFrameTime fixedFrameTime;
        private MotionData motionData = new();
        private const int framesPerSecond = 30;
        private float startTime;
        private float startTimeInReplayClip;
        private bool allowRecording;

        public bool IsRecording { get; private set; }
        
        
        private void Awake() {
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(RecordFrame);
        }

        private void Start() {
            replayManager = FindObjectOfType<ReplayManager>();
            recordingIconSwitcher = FindObjectOfType<RecordingIconSwitcher>();
            originalAudioSource = replayManager.GetComponent<AudioSource>();
            replayManager.OnReplayStart.AddListener(DisableCommentaryMode);
            replayManager.OnReplayPaused.AddListener(EnableCommentaryMode);
            replayManager.OnReplayFinished.AddListener(DisableCommentaryMode);
            replayManager.OnEnableReplayMode.AddListener(EnableCommentaryMode);
            replayManager.OnDisableReplayMode.AddListener(DisableCommentaryMode);

            recordButton.action.Enable();
            recordButton.action.performed += _ => ToggleRecording();
        }

        private void Update() {
            if(!IsRecording) return;
            fixedFrameTime.Update();
        }
        
        private void EnableCommentaryMode() {
            allowRecording = true;
        }

        private void DisableCommentaryMode() {
            allowRecording = false;
            if(IsRecording) {
                ToggleRecording();
            }
        }
        
        public void ToggleRecording() {
            if(!IsRecording && allowRecording) {
                IsRecording = !IsRecording;
                recordingIconSwitcher.SetIsRecording(IsRecording);
                StartRecording();
            }
            else if(IsRecording) {
                IsRecording = !IsRecording;
                recordingIconSwitcher.SetIsRecording(IsRecording);
                StopRecording();
                originalAudioSource.mute = false;
                var originalMotionData = replayManager.GetMotionData();
                var fileName = CreateFileName();
                
                // Workaround to set the audio recording timestamp to the first keyframe's timestamp. Otherwise, it's 0.
                motionData.audioRecordings[0].timestamp = motionData.firstFrameTimestamp;
                
                originalMotionData.insertions.Add(new VRRecorder.Core.Commentary {
                    timestamp = startTimeInReplayClip,
                    durationInSeconds = motionData.clipLengthInSeconds,
                    fileName = fileName
                });
                
                RecordManager.SaveRecording(motionData, fileName);
                RecordManager.SaveRecording(originalMotionData, replayManager.GetLoadedFilePath());
                FileUtils.SaveToRecFile(originalMotionData, replayManager.GetLoadedFilePath());
                replayManager?.LoadMotionDataFromFile(replayManager.GetLoadedFilePath());
            }
        }

        private void StartRecording() {
            startTime = Time.time;
            motionData = new MotionData(); // Reset the motion data.
            recordingIndicator?.SetActive(true);
            touchIndicatorImage.sprite = touchEnabledSprite;
            audioRecorder.allowAudioRecording = true;
            originalAudioSource.mute = true;
            startTimeInReplayClip = replayManager.ReplayTimeInSeconds;
            audioRecorder.StartRecording();
            objectRecorder?.StartRecording(motionData);
            SetInteractionsAllowed(true);
        }
        
        private void StopRecording() {
            if(recordingIndicator) recordingIndicator.SetActive(false);
            if(audioRecorder) {
                if(audioRecorder.IsRecording) audioRecorder.StopRecordingAndSave();
                audioRecorder.allowAudioRecording = false;
            }
            motionData.framesPerSecond = framesPerSecond;
            motionData.clipLengthInSeconds = motionData.totalFrameCount / ((float)framesPerSecond);
            var availableTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);
            audioRecorder.CollectAudioRecordings(motionData, availableTimestamps, startTime);
            SetInteractionsAllowed(false);
        }

        private void RecordFrame() {
            var timestamp = Time.time - startTime;
            if(Mathf.Approximately(motionData.firstFrameTimestamp, -1)) motionData.firstFrameTimestamp = timestamp;
            motionData.lastFrameTimestamp = timestamp;
            motionData.totalFrameCount++;
            gestureRecorder?.RecordFrame(motionData, timestamp);
            objectRecorder?.RecordFrame(motionData, timestamp);
            eventRecorder?.CollectEvents(motionData, timestamp);
        }

        private string CreateFileName() {
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
            return $"insertion_{timestamp}.json";
        }
        
        private void SetInteractionsAllowed(bool value) {
            foreach(var controller in XRInteractionControllers) {
                controller.enableInputActions = value;
            }
        }
    }
}