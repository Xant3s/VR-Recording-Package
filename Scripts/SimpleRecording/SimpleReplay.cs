using System;
using System.IO;
using Bookmarks;
using EventRecording;
using UnityEngine;
using VRRecorder.AudioRecording;
using VRRecorder.Utils;

namespace VRRecorder.SimpleRecording {
    public class SimpleReplay : ReplayManager {
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private TextAsset initialReplayClip;
        [SerializeField] private Transform leftHandReplayTarget;
        [SerializeField] private Transform rightHandReplayTarget;
        [SerializeField] private Transform[] recordTransforms;
        private EventRegistry eventRegistry;
        private BookmarkManager bookmarkManager;
        private CommentaryUI commentaryUI;
        private CommentaryReplay commentaryReplay;
        private MotionData motionData;
        private FixedFrameTime fixedFrameTime;
        private Animator leftHandReplayAnimator;
        private Animator rightHandReplayAnimator;
        private string loadedFilePath;
        private static readonly int gripParam = Animator.StringToHash("Grip");
        private static readonly int triggerParam = Animator.StringToHash("Trigger");
        private int currentFrameIndex;


        private void Awake() {
            eventRegistry = FindObjectOfType<EventRegistry>();
            bookmarkManager = FindObjectOfType<BookmarkManager>();
            audioReplay = FindObjectOfType<AudioReplay>();
            commentaryUI = FindObjectOfType<CommentaryUI>();
            commentaryReplay = FindObjectOfType<CommentaryReplay>();
            leftHandReplayAnimator = leftHandReplayTarget?.GetComponent<Animator>();
            rightHandReplayAnimator = rightHandReplayTarget?.GetComponent<Animator>();
            FindObjectOfType<ReplayUI>()?.timeSlider?.onValueChanged.AddListener(JumpToTime);
        }
        
        private void Start() {
            if(initialReplayClip != null) {
                motionData = JsonUtility.FromJson<MotionData>(initialReplayClip.text);
                SetMotionData(motionData);
            }
            leftHandReplayTarget.gameObject.SetActive(false);
            rightHandReplayTarget.gameObject.SetActive(false);
            leftHandReplayAnimator = leftHandReplayTarget?.GetComponentInChildren<Animator>();
            rightHandReplayAnimator = rightHandReplayTarget?.GetComponentInChildren<Animator>();
        }
        
        private void Update() {
            if(!IsPlaying || TrajectoriesNullOrEmpty()) return;
            fixedFrameTime.Update();
        }

        public void LoadMotionDataFromFile(string filePath) {
            loadedFilePath = filePath;
            var clip = System.IO.File.ReadAllText(filePath);
            SetMotionData(JsonUtility.FromJson<MotionData>(clip));
        }

        public void SetMotionData(MotionData motionData) {
            this.motionData = motionData;
            clipLengthInSeconds = motionData.clipLengthInSeconds;
            var eitherTrajectory = GetEitherValidTrajectory();
            currentFrameIndex = Mathf.FloorToInt(eitherTrajectory.keyframes.Count * NormalizedStartTime);
            fixedFrameTime = new FixedFrameTime(motionData.framesPerSecond);
            fixedFrameTime.SetCallback(PlayNextFrame);
            fixedFrameTime.speed = speed;
            if(bookmarkManager != null) {
                bookmarkManager.ClearBookmarks();
                bookmarkManager.CreateBookmarks(motionData);
            }
            if(commentaryUI != null) {
                commentaryUI.ClearAnnotations();
                commentaryUI.CreateAnnotations(motionData);
            }
        }
        
        public override void TogglePlayState() {
            var eitherTrajectory = GetEitherValidTrajectory();
            var clipFinished = currentFrameIndex >= eitherTrajectory.keyframes.Count;
            if(clipFinished) JumpToTime(0);
            base.TogglePlayState();
            leftHandReplayTarget.gameObject.SetActive(IsPlaying);
            rightHandReplayTarget.gameObject.SetActive(IsPlaying);
            if(audioReplay != null) {
                if(IsPlaying) {
                    audioReplay.Resume();
                }
                else {
                    audioReplay.Pause();
                }
            }
            if(commentaryReplay != null) {
                commentaryReplay.TogglePlayState();
            }
        }
        
        public bool HasInitialReplayClip() => initialReplayClip != null;
        
        public MotionData GetMotionData() => motionData;
        
        public string GetLoadedFilePath() => loadedFilePath;

        private void PlayNextFrame() {
            var eitherTrajectory = GetEitherValidTrajectory();
            
            if(currentFrameIndex >= eitherTrajectory.keyframes.Count) {
                if(IsLooping) {
                    // Apply inverse events to all events that have happened so far.
                    for(var i = currentFrameIndex - 1; i > 0; i--) {    // -1 because frameIndex points to the next frame to replay.
                        foreach(var eventId in motionData.eventList.eventKeyframes[i].eventIds) {
                            eventRegistry.GetInverseAction(new Guid(eventId))?.Invoke();
                        }
                    }
    
                    // Jump to start.
                    currentFrameIndex = 0;
                    
                    PlayNextFrame();    // Play one frame to ensure hands are in the correct position.
                }
                else {
                    IsPlaying = false;
                    OnReplayFinished?.Invoke();
                    return;
                }
            }

            if(leftHandReplayTarget) {
                leftHandReplayTarget.position = motionData.leftHandTrajectory.keyframes[currentFrameIndex].position;
                leftHandReplayTarget.rotation = motionData.leftHandTrajectory.keyframes[currentFrameIndex].rotation;
                leftHandReplayAnimator.SetFloat(triggerParam, motionData.leftHandTrajectory.keyframes[currentFrameIndex].animationName == "pinch" ? 1 : 0);
                leftHandReplayAnimator.SetFloat(gripParam, motionData.leftHandTrajectory.keyframes[currentFrameIndex].animationName == "fist" ? 1 : 0);
            }

            if(rightHandReplayTarget) {
                rightHandReplayTarget.position = motionData.rightHandTrajectory.keyframes[currentFrameIndex].position;
                rightHandReplayTarget.rotation = motionData.rightHandTrajectory.keyframes[currentFrameIndex].rotation;
                rightHandReplayAnimator.SetFloat(triggerParam, motionData.rightHandTrajectory.keyframes[currentFrameIndex].animationName == "pinch" ? 1 : 0);
                rightHandReplayAnimator.SetFloat(gripParam, motionData.rightHandTrajectory.keyframes[currentFrameIndex].animationName == "fist" ? 1 : 0);
            }

            if(recordTransforms != null) {
                for(var i = 0; i < recordTransforms.Length; i++) {
                    var recordTransform = recordTransforms[i];
                    var keyframe = motionData.recordedObjectTrajectories[i].keyframes[currentFrameIndex];
                    recordTransform.position = keyframe.position;
                    recordTransform.rotation = keyframe.rotation;
                }
            }

            if(eventRegistry != null) {
                foreach(var actionId in motionData.eventList.eventKeyframes[currentFrameIndex].eventIds) {
                    eventRegistry.GetAction(new Guid(actionId)).Invoke();
                }
            }

            if(audioReplay != null) {
                audioReplay.TryStartPlayingAudio(motionData, GetEitherValidTrajectory().keyframes[currentFrameIndex].timestamp);
            }

            if(commentaryReplay != null) {
                commentaryReplay.TryStartPlayingCommentary(motionData, GetEitherValidTrajectory().keyframes[currentFrameIndex].timestamp);
            }

            ReplayTimeInSeconds = eitherTrajectory.keyframes[currentFrameIndex].timestamp;
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;
            currentFrameIndex++;
        }

        public void JumpToTime(float normalizedTargetTime) {
            var frameIndexBeforeJumping = currentFrameIndex;
            
            // Get target frame index:
            // A faster method would be to estimate which keyframe is closest to the target time,
            // then search in both directions (time-wise) and abort as soon as the time delta is increasing again.
            var eitherTrajectory = GetEitherValidTrajectory();
            var targetTime = normalizedTargetTime * clipLengthInSeconds;
            var minDelta = float.MaxValue;
            for(var i = 0; i < eitherTrajectory.keyframes.Count; i++) {
                var delta = Mathf.Abs(eitherTrajectory.keyframes[i].timestamp - targetTime);
                if(delta < minDelta) {
                    minDelta = delta;
                    currentFrameIndex = i;
                }
                else {
                    break; // currentFrameIndex is now set to the closest keyframe.
                }
            }
            
            if(currentFrameIndex == frameIndexBeforeJumping) {
                // nothing to do.
                return;
            }

            var jumpDirectionIsForward = currentFrameIndex > frameIndexBeforeJumping;
            var jumpStep = jumpDirectionIsForward ? 1 : -1;
            var startIndex = Math.Max(frameIndexBeforeJumping - 1, 0);  // -1 because frameIndex points to the next frame to replay.
            
            // apply actions/inverseActions until the target time is reached.
            for(var i = startIndex; i != currentFrameIndex; i += jumpStep) {
                foreach(var actionId in motionData.eventList.eventKeyframes[i].eventIds) {
                    if(jumpDirectionIsForward) {
                        eventRegistry.GetAction(new Guid(actionId)).Invoke();
                    }
                    else {
                        eventRegistry.GetInverseAction(new Guid(actionId)).Invoke();
                    }
                }
            }

            if(audioReplay != null) {
                audioReplay.JumpToTime(targetTime, motionData);
                if(IsPlaying) audioReplay.Resume();
            }
            
            if(commentaryReplay != null) {
                var playingCommentary = false;
                foreach(var commentary in motionData.commentaries) {
                    var startTime = commentary.timestamp;
                    var endTime = commentary.timestamp + commentary.durationInSeconds;
                    if(targetTime >= startTime && targetTime <= endTime) {
                        playingCommentary = true;
                        var filePath = Path.Combine(FileUtils.GetRecordingsPath(), commentary.fileName);
                        commentaryReplay.LoadMotionDataFromFile(filePath);
                        var commentaryNormalizedTargetTime = (targetTime - startTime) / commentary.durationInSeconds;
                        Debug.Log($"commentary normalized time: {commentaryNormalizedTargetTime}");
                        commentaryReplay.JumpToTime(commentaryNormalizedTargetTime);
                        commentaryReplay.SetPlayState(IsPlaying);
                        break;
                    }
                }

                if(!playingCommentary) {
                    Debug.Log("out of bounds, disable and jump to 0");
                    commentaryReplay.Unload();
                }
            }
            
            PlayNextFrame();    // Play one frame to ensure hands are in the correct position.
        }

        private bool TrajectoriesNullOrEmpty() {
            return (motionData.leftHandTrajectory == null && motionData.rightHandTrajectory == null) ||
                   (motionData.leftHandTrajectory?.keyframes.Count == 0 && motionData.rightHandTrajectory?.keyframes.Count == 0);
        }

        // Return the trajectory that has more keyframes. They should either have the same number of keyframes or one of them should have 0.
        private HandTrajectory GetEitherValidTrajectory() {
            if(motionData.leftHandTrajectory == null && motionData.rightHandTrajectory == null) return null;
            if(motionData.leftHandTrajectory?.keyframes.Count > motionData.rightHandTrajectory?.keyframes.Count) {
                return motionData.leftHandTrajectory;
            }
            return motionData.rightHandTrajectory;
        }
    }
}