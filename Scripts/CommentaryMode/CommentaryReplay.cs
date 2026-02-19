using System.IO;
using Core;
using UnityEngine;
using VRRecorder.AudioRecording;
using VRRecorder.Core;
using VRRecorder.GestureRecording;
using VRRecorder.Utils;

namespace CommentaryMode {
    public class CommentaryReplay : Player {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private GestureReplay gestureReplay;
        private MotionData annotationMotionData;
        private Annotation loadedCommentary;

        /// <summary>
        /// How far ahead (in seconds) to preload commentary or original audio chunks.
        /// </summary>
        private const float LOOKAHEAD_SECONDS = 2.0f;

        /// <summary>
        /// Tracks which commentary has been preloaded to avoid repeated requests.
        /// </summary>
        private Annotation _preloadedCommentary;

        /// <summary>
        /// Tracks whether original audio has been preloaded for the end of the current commentary.
        /// </summary>
        private bool _preloadedOriginalForEnd;


        public override void StopReplay() {
            audioReplay.StopReplay();
            gestureReplay.StopReplay();
        }

        public override void Pause() {
            audioReplay.Pause();
            gestureReplay.Pause();
        }

        public override void EvaluateNextKeyframe(MotionData motionData, int currentFrameIndex) {
            var currentTimestamp = replayManager.ReplayTimeInSeconds;
            var isNextFrameEndOfCommentary = !MotionDataUtils.TimestampWithinAnyCommentary(motionData, currentTimestamp) && loadedCommentary != null;
            
            if(isNextFrameEndOfCommentary) {
                ResetPlayState(motionData, currentTimestamp);
                return;
            }
            
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryThatStartsAtTimestamp(motionData, currentTimestamp);
            var newCommentaryFound = commentaryToPlay != null && loadedCommentary != commentaryToPlay;
            
            if(newCommentaryFound) {
                LoadCommentary(commentaryToPlay);
                gestureReplay.StartReplay(annotationMotionData);
                StartToPlayAudio(annotationMotionData, 0, true);
            }
        }

        public override void PlayNextKeyframe(MotionData motionData, int currentFrameIndex) {
            if(loadedCommentary != null) {
                PlayGestureFrame(motionData, currentFrameIndex);

                // Lookahead: if we're near the end of the current commentary,
                // preload original recording audio for seamless return.
                PreloadOriginalAudioForCommentaryEnd(motionData);
            }
            else {
                // Lookahead: if a commentary is approaching, preload its audio chunks.
                PreloadUpcomingCommentaryAudio(motionData);
            }
        }

        /// <summary>
        /// Preloads the annotation audio chunks for a commentary that will start within LOOKAHEAD_SECONDS.
        /// Only loads once per commentary to avoid repeated I/O on every frame.
        /// </summary>
        private void PreloadUpcomingCommentaryAudio(MotionData motionData) {
            if (motionData?.commentaries == null || replayManager.Reader == null) return;

            var currentTime = replayManager.ReplayTimeInSeconds;
            foreach (var commentary in motionData.commentaries) {
                float timeUntilStart = commentary.timestamp - currentTime;
                if (timeUntilStart > 0 && timeUntilStart <= LOOKAHEAD_SECONDS && _preloadedCommentary != commentary) {
                    _preloadedCommentary = commentary;
                    Debug.Log($"[CommentaryReplay] Preloading audio for upcoming commentary at {commentary.timestamp:F2}s (in {timeUntilStart:F2}s)");

                    // Pre-load annotation data (including ChunkMap) so it's ready when we arrive
                    var preloadData = replayManager.Reader.ReadAnnotationData(commentary);
                    if (preloadData?.audioRecordings != null && preloadData.audioRecordings.Count > 0) {
                        var audioRec = preloadData.audioRecordings[0];
                        var chunks = replayManager.Reader.GetAudioChunkList(audioRec.fileName);
                        int preloadCount = System.Math.Min(chunks.Count, 5);
                        for (int i = 0; i < preloadCount; i++) {
                            replayManager.Reader.RequestAudioChunk(chunks[i].chunkIndex, chunks[i].isAnnotation);
                        }
                    }
                    break; // Only preload the next upcoming one
                }
            }
        }

        /// <summary>
        /// Preloads original recording audio chunks when the current commentary is about to end.
        /// Ensures seamless transition back to the original audio.
        /// </summary>
        private void PreloadOriginalAudioForCommentaryEnd(MotionData motionData) {
            if (loadedCommentary == null || replayManager.Reader == null || _preloadedOriginalForEnd) return;

            var currentTime = replayManager.ReplayTimeInSeconds;
            float commentaryEnd = loadedCommentary.timestamp + loadedCommentary.durationInSeconds;
            float timeUntilEnd = commentaryEnd - currentTime;

            if (timeUntilEnd > 0 && timeUntilEnd <= LOOKAHEAD_SECONDS) {
                _preloadedOriginalForEnd = true;
                Debug.Log($"[CommentaryReplay] Preloading original audio for commentary end at {commentaryEnd:F2}s (in {timeUntilEnd:F2}s)");

                // Find the original audio recording for the return timestamp
                if (motionData.audioRecordings != null && motionData.audioRecordings.Count > 0) {
                    var originalAudio = motionData.audioRecordings[0]; // Primary recording audio
                    var chunks = replayManager.Reader.GetAudioChunkList(originalAudio.fileName);
                    if (chunks.Count > 0) {
                        // Find which chunk corresponds to the return time
                        var timestamps = replayManager.Reader.GetAudioChunkTimestamps(originalAudio.fileName);
                        int targetChunk = 0;
                        if (timestamps != null) {
                            for (int i = 0; i < timestamps.Count; i++) {
                                if (timestamps[i].startTime <= commentaryEnd) targetChunk = i;
                                else break;
                            }
                        }
                        // Preload a few chunks around the return point
                        int preloadCount = System.Math.Min(5, chunks.Count - targetChunk);
                        for (int i = 0; i < preloadCount; i++) {
                            replayManager.Reader.RequestAudioChunk(
                                chunks[targetChunk + i].chunkIndex, chunks[targetChunk + i].isAnnotation);
                        }
                    }
                }
            }
        }
        
        public override void EvaluateKeyframeAtIndex(MotionData motionData, int frameIndex) {
            var targetTimestamp = MotionDataUtils.GetTimestampForIndex(motionData, frameIndex);
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryForTimestamp(motionData, targetTimestamp);
            var isTargetFrameOutsideOfCommentary = !MotionDataUtils.TimestampWithinAnyCommentary(motionData, targetTimestamp) && loadedCommentary != null;
            var isTargetFrameInAnotherCommentary = commentaryToPlay != loadedCommentary && loadedCommentary != null;

            if(isTargetFrameOutsideOfCommentary || isTargetFrameInAnotherCommentary) {
                ResetPlayState(motionData, targetTimestamp);
            }
            
            if(commentaryToPlay != null) {
                LoadCommentary(commentaryToPlay);
            }
        }

        public override void JumpToKeyframeAtIndex(MotionData motionData, int targetFrameIndex, int frameIndexBeforeJumping) {
            var isPlaying = GlobalStateMachine.Instance.IsPlaying;
            JumpToTime(motionData, isPlaying, targetFrameIndex);
        }
        
        private void JumpToTime(MotionData motionData, bool isPlaying, int targetIndex) {
            if(loadedCommentary != null) {
                var targetTimestamp = MotionDataUtils.GetTimestampForIndex(motionData, targetIndex);
                var audioClipStartTime = targetTimestamp - loadedCommentary.timestamp;
                gestureReplay.StartReplay(annotationMotionData);
                PlayGestureFrame(annotationMotionData, targetIndex);
                StartToPlayAudio(annotationMotionData, audioClipStartTime, isPlaying);
            }
        }

        private void LoadCommentary(Annotation commentary) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.CommentaryConfiguration());
            loadedCommentary = commentary;
            _preloadedOriginalForEnd = false; // Reset for this new commentary
            annotationMotionData = replayManager.Reader.ReadAnnotationData(commentary);
        }

        private void StartToPlayAudio(MotionData commentaryData, float audioClipStartTime, bool isPlaying) {
            if (commentaryData.audioRecordings == null || commentaryData.audioRecordings.Count == 0) {
                Debug.LogWarning($"[CommentaryReplay] No audio found for commentary starting at {commentaryData.firstFrameTimestamp:F2}");
                return;
            }

            var audioRecording = commentaryData.audioRecordings[0];
            // StartCoroutine(audioReplay.LoadAudioClip(audioFilePath, audioRecording.data, isPlaying, audioClipStartTime)); // OLD
            
            // NEW: Use the safe public method
            // Seamless: frames keep advancing, audio chunks should already be preloaded.
            audioReplay.PlayAudioData(audioRecording.fileName, audioRecording.data, audioRecording.durationInSeconds, isPlaying, audioClipStartTime, seamless: true);
        }

        private void PlayGestureFrame(MotionData motionData, int currentFrameIndex) {
            var currentTimestamp = replayManager.ReplayTimeInSeconds;
            var timeIntoCommentary = currentTimestamp - loadedCommentary.timestamp;
            var frameIndexInCommentary = Mathf.FloorToInt(timeIntoCommentary * annotationMotionData.framesPerSecond);
            if (frameIndexInCommentary >= annotationMotionData.totalFrameCount || frameIndexInCommentary < 0) return;
            if (!annotationMotionData.frames.IsLoaded(frameIndexInCommentary)) return;
            gestureReplay.PlayNextKeyframe(annotationMotionData, frameIndexInCommentary);
        }
        
        private void ResetPlayState(MotionData data, float timestamp) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
            StopReplay();
            loadedCommentary = null;
            annotationMotionData = null;
            replayManager.Reader?.UnloadAnnotation();
            audioReplay.JumpToTime(timestamp, data, true, seamless: true);  // Restore original audio data.
        }
    }
}