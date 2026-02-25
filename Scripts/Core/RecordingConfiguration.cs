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
        
        
        public Action<MotionData, float, string, Annotation> saveStrategy = SaveAsNewRecording;
        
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

        private static void SaveAsNewRecording(MotionData motionData, float startTimeInReplayClip, string streamingFilePath, Annotation annotation) {
            // File was already streamed to disk by StreamingRecordingWriter.
            // Nothing more to do.
            if(!string.IsNullOrEmpty(streamingFilePath) && File.Exists(streamingFilePath)) {
                UnityEngine.Debug.Log($"[SaveAsNewRecording] Recording saved via streaming: {streamingFilePath}");
            }
        }

        private static void SaveAsInsertion(MotionData motionData, float startTimeInReplayClip, string streamingFilePath, Annotation annotation) {
            var replayManager = Object.FindObjectOfType<ReplayManager>();
            var targetFile = replayManager.GetLoadedFilePath();
            
            // If streamingFilePath is the target file, it means RecordManager already appended the data directly.
            // So we just update the runtime state without reloading the file.
            if (streamingFilePath == targetFile && annotation != null) {
                 AnnotationHelper.Instance.AddAnnotationToRuntimeState(annotation, false);
            }
            else {
                // Fallback: Append via serializer (slow path, but shouldn't happen for direct streaming)
                var fileName = FileUtils.GenerateFileName(GlobalState.RecordingInsertion);
                motionData.firstFrameTimestamp = startTimeInReplayClip;
                BinaryRecordingSerializer.AppendRecording(targetFile, motionData, BinaryRecordingSerializer.AnnotationType.Insertion, fileName);
                
                if(File.Exists(streamingFilePath) && streamingFilePath != targetFile) File.Delete(streamingFilePath);
                AnnotationHelper.Instance.ReloadAfterAnnotationChange();
            }
            
            replayManager.RefreshMetadata();
        }

        private static void SaveAsCommentary(MotionData motionData, float startTimeInReplayClip, string streamingFilePath, Annotation annotation) {
            var replayManager = Object.FindObjectOfType<ReplayManager>();
            var fileOverwriteDialog = Object.FindObjectOfType<FileOverwriteDialog>();
            var targetFile = replayManager.GetLoadedFilePath();

            var fileName = !string.IsNullOrEmpty(motionData.savegameId) ? motionData.savegameId : FileUtils.GenerateFileName(GlobalState.RecordingCommentary);
            motionData.firstFrameTimestamp = startTimeInReplayClip;
            
            // Check for overlap against *original* state (loaded in memory)
            var originalMotionData = replayManager.GetMotionData();
            
            // If annotation is passed, use it, otherwise create a temporary one for overlap check
            var newCommentary = annotation ?? new Annotation {
                timestamp = startTimeInReplayClip,
                durationInSeconds = motionData.clipLengthInSeconds,
                fileName = fileName
            };
                    
            var hasOverlap = MotionDataUtils.CheckHasOverlap(newCommentary, originalMotionData);
            
            if(hasOverlap) {
                 bool wasDirectlyAppended = streamingFilePath == targetFile;
                 fileOverwriteDialog.ShowDialog(resolution => 
                     HandleCommentaryOverwrite(resolution, targetFile, motionData, fileName, wasDirectlyAppended, streamingFilePath, newCommentary));
            }
            else {
                if (streamingFilePath == targetFile && annotation != null) {
                    AnnotationHelper.Instance.AddAnnotationToRuntimeState(annotation, true);
                }
                else {
                    BinaryRecordingSerializer.AppendRecording(targetFile, motionData, BinaryRecordingSerializer.AnnotationType.Commentary, fileName);
                    if(File.Exists(streamingFilePath) && streamingFilePath != targetFile) File.Delete(streamingFilePath);
                    AnnotationHelper.Instance.ReloadAfterAnnotationChange();
                }
            }
            
            replayManager.RefreshMetadata();
        }
        
        private static void HandleCommentaryOverwrite(OverwriteResolution resolution, string targetFile,
            MotionData motionData, string fileName, bool wasDirectlyAppended, string tempFilePath, Annotation newAnnotation) {
            
            if(resolution == OverwriteResolution.OverwriteExisting) {
                // Remove Old Overlapping Annotations. 
                var replayManager = Object.FindObjectOfType<ReplayManager>();
                var originalMotionData = replayManager.GetMotionData();
                
                var overlapping = MotionDataUtils.GetOverlappingCommentaries(newAnnotation, originalMotionData);
                foreach(var overlappingFileName in overlapping) {
                    // Update disk
                    BinaryRecordingSerializer.RemoveAnnotation(targetFile, overlappingFileName);
                    // Update memory
                    var existing = originalMotionData.commentaries.Find(c => c.fileName == overlappingFileName);
                    if(existing != null) originalMotionData.commentaries.Remove(existing);
                }
                
                // Add the new one
                if (wasDirectlyAppended) {
                     // It's already on disk. Just update memory.
                     AnnotationHelper.Instance.AddAnnotationToRuntimeState(newAnnotation, true);
                }
                else {
                     BinaryRecordingSerializer.AppendRecording(targetFile, motionData, BinaryRecordingSerializer.AnnotationType.Commentary, fileName);
                     if(File.Exists(tempFilePath)) File.Delete(tempFilePath);
                     AnnotationHelper.Instance.ReloadAfterAnnotationChange();
                }
            }
            else {
                 // Discard / Keep Existing
                 if (wasDirectlyAppended) {
                     // The new annotation was already written to the file. Remove it from disk.
                     BinaryRecordingSerializer.RemoveAnnotation(targetFile, fileName);
                     // No need to reload if we assume memory wasn't touched yet (which it wasn't).
                     // But strictly speaking, file changed then reverted. Memory matches file.
                 }
                 else {
                     if(File.Exists(tempFilePath)) File.Delete(tempFilePath);
                 }
            }
        }
    }
}