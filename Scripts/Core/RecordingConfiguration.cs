using System;
using System.IO;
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
        
        
        public Action<MotionData, float, string> saveStrategy = SaveAsNewRecording;
        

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

        private static void SaveAsNewRecording(MotionData motionData, float startTimeInReplayClip, string streamingFilePath) {
            // File was already streamed to disk by StreamingRecordingWriter.
            // Nothing more to do.
            if(!string.IsNullOrEmpty(streamingFilePath) && File.Exists(streamingFilePath)) {
                UnityEngine.Debug.Log($"[SaveAsNewRecording] Recording saved via streaming: {streamingFilePath}");
            }
        }

        private static void SaveAsInsertion(MotionData motionData, float startTimeInReplayClip, string streamingFilePath) {
            var replayManager = Object.FindObjectOfType<ReplayManager>();
            var fileName = FileUtils.GenerateFileName();
            var targetFile = replayManager.GetLoadedFilePath();
            
            motionData.firstFrameTimestamp = startTimeInReplayClip;
            
            BinaryRecordingSerializer.AppendRecording(targetFile, motionData, BinaryRecordingSerializer.AnnotationType.Insertion, fileName);
            AnnotationHelper.Instance.ReloadAfterAnnotationChange();
        }

        private static void SaveAsCommentary(MotionData motionData, float startTimeInReplayClip, string streamingFilePath) {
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
                 // Discard: nothing was written to disk yet, safe to return.
            }
        }
    }
}