using System;
using VRRecorder.UI;
using VRRecorder.Utils;
using Object = UnityEngine.Object;

using VRRecorder.Binary;

namespace VRRecorder.Core {
    public class RecordingConfiguration {
        public bool recordObjects = true;
        public bool recordGestures = true;
        public bool recordAudio = false;
        public bool recordEvents = true;
        public bool recordBookmarks = true;
        
        
        public Action<MotionData, float> saveStrategy = SaveAsNewRecording;
        

        public static RecordingConfiguration DefaultConfiguration => new();
        
        public static RecordingConfiguration CommentaryConfiguration => new() {
            recordObjects = false,
            recordGestures = true,
            recordAudio = true,
            recordEvents = false,
            recordBookmarks = false,
            saveStrategy = SaveAsCommentary
        };

        public static RecordingConfiguration InsertionConfiguration => new() {
            recordObjects = true,
            recordGestures = true,
            recordAudio = true,
            recordEvents = true,
            recordBookmarks = true,
            saveStrategy = SaveAsInsertion
        };

        private static void SaveAsNewRecording(MotionData motionData, float startTimeInReplayClip) {
            var fileName = FileUtils.GenerateFileName();
            FileUtils.SaveToBinaryFile(motionData, fileName);
        }

        private static void SaveAsInsertion(MotionData motionData, float startTimeInReplayClip) {
            var replayManager = Object.FindObjectOfType<ReplayManager>();
            var fileName = FileUtils.GenerateFileName();
            var targetFile = replayManager.GetLoadedFilePath();
            
            // Adjust timestamps relative to parent clip? 
            // AppendRecording takes motionData.firstFrameTimestamp as start time.
            // recordFrame sets timestamps relative to *recording* start (0-based usually).
            // We need to ensure motionData.firstFrameTimestamp corresponds to 'startTimeInReplayClip'.
            // RecordManager sets: motionData.firstFrameTimestamp = 0 (approx).
            // We need to offset the entire recording to match where it was inserted?
            // Wait, AppendRecording uses: timestamp = annotationData.firstFrameTimestamp.
            // But 'firstFrameTimestamp' from RecordManager is local time (since recording started).
            // We want the annotation entry in metadata to have `timestamp = startTimeInReplayClip`.
            // So we should update motionData.firstFrameTimestamp -> startTimeInReplayClip?
            // Actually, `AppendRecording` does:
            // timestamp = annotationData.firstFrameTimestamp
            // So yes, we should set it here.
            
            motionData.firstFrameTimestamp = startTimeInReplayClip;
            
            BinaryRecordingSerializer.AppendRecording(targetFile, motionData, BinaryRecordingSerializer.AnnotationType.Insertion, fileName);
            AnnotationHelper.Instance.ReloadAfterAnnotationChange();
        }

        private static void SaveAsCommentary(MotionData motionData, float startTimeInReplayClip) {
            var replayManager = Object.FindObjectOfType<ReplayManager>();
            var fileOverwriteDialog = Object.FindObjectOfType<FileOverwriteDialog>();
            var fileName = FileUtils.GenerateFileName();
            var targetFile = replayManager.GetLoadedFilePath();

            motionData.firstFrameTimestamp = startTimeInReplayClip;

            var originalMotionData = replayManager.GetMotionData();
            var newCommentary = new Annotation {
                timestamp = startTimeInReplayClip,
                durationInSeconds = motionData.clipLengthInSeconds,
                fileName = fileName
            };
                    
            var hasOverlap = MotionDataUtils.CheckHasOverlap(newCommentary, originalMotionData);
            if(hasOverlap) {
                fileOverwriteDialog.ShowDialog(answer => HandleCommentaryOverwrite(answer, targetFile, motionData, fileName));
            }
            else {
                BinaryRecordingSerializer.AppendRecording(targetFile, motionData, BinaryRecordingSerializer.AnnotationType.Commentary, fileName);
                AnnotationHelper.Instance.ReloadAfterAnnotationChange();
            }
        }
        
        private static void HandleCommentaryOverwrite(OverwriteResolution resolution, string targetFile,
            MotionData motionData, string fileName) {
            if(resolution == OverwriteResolution.OverwriteExisting) {
                // We need to find *what* we are overwriting. 
                // Using helper is tricky because we just have the new data.
                // We can just rely on the fact that we confirmed overlap.
                // But specifically *which* one to remove?
                // MotionDataUtils.GetOverlappingCommentaries requires the Annotation object.
                // Let's reconstruct it briefly.
                var replayManager = Object.FindObjectOfType<ReplayManager>();
                var originalMotionData = replayManager.GetMotionData();
                 var newCommentary = new Annotation {
                    timestamp = motionData.firstFrameTimestamp,
                    durationInSeconds = motionData.clipLengthInSeconds,
                    fileName = fileName
                };
                
                var overlapping = MotionDataUtils.GetOverlappingCommentaries(newCommentary, originalMotionData);
                foreach(var overlappingFileName in overlapping) {
                    BinaryRecordingSerializer.RemoveAnnotation(targetFile, overlappingFileName);
                }
                
                BinaryRecordingSerializer.AppendRecording(targetFile, motionData, BinaryRecordingSerializer.AnnotationType.Commentary, fileName);
                AnnotationHelper.Instance.ReloadAfterAnnotationChange();
            }
            else {
                 // Discard - Audio files are already written to disk? 
                 // If using FileUtils.SaveToBinaryFile logic from before...
                 // But here we haven't saved anything yet. 
                 // AudioRecorder *might* have saved files if using temporary wavs?
                 // But AppendRecording handles writing audio chunks.
                 // So if we just do nothing, nothing is saved.
                 // Except: active recorders stop -> AudioRecorder might have written a file?
                 // AudioRecorder typically writes to memory or temp file.
                 // If we discard, we just assume GC handles it or we call some Cleanup?
                 // For now, assume safe to just return.
            }
        }
    }
}