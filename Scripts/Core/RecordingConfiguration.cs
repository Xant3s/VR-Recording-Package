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


        public Action<Metadata, float, string, Annotation> saveStrategy = SaveAsNewRecording;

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

        private static void SaveAsNewRecording(Metadata metadata, float startTimeInReplayClip, string streamingFilePath,
            Annotation annotation) {
            // File was already streamed to disk by StreamingRecordingWriter.
            // Nothing more to do.
            if(!string.IsNullOrEmpty(streamingFilePath) && File.Exists(streamingFilePath)) {
                UnityEngine.Debug.Log($"[SaveAsNewRecording] Recording saved via streaming: {streamingFilePath}");
            }
        }

        private static void SaveAsInsertion(Metadata metadata, float startTimeInReplayClip, string streamingFilePath,
            Annotation annotation) {
            var replayManager = Object.FindObjectOfType<ReplayManager>();
            if(annotation != null)
                AnnotationHelper.Instance.AddAnnotationToRuntimeState(annotation, false);
            replayManager.RefreshMetadata();
        }

        private static void SaveAsCommentary(Metadata metadata, float startTimeInReplayClip, string streamingFilePath,
            Annotation annotation) {
            var replayManager = Object.FindObjectOfType<ReplayManager>();
            var fileOverwriteDialog = Object.FindObjectOfType<FileOverwriteDialog>();
            var targetFile = replayManager.GetLoadedFilePath();

            if(annotation == null) {
                replayManager.RefreshMetadata();
                return;
            }

            var originalMetadata = replayManager.GetMetadata();
            var hasOverlap = MetadataUtils.CheckHasOverlap(annotation, originalMetadata);

            if(hasOverlap) {
                fileOverwriteDialog.ShowDialog(resolution =>
                    HandleCommentaryOverwrite(resolution, targetFile, annotation));
            }
            else {
                AnnotationHelper.Instance.AddAnnotationToRuntimeState(annotation, true);
            }

            replayManager.RefreshMetadata();
        }

        private static void HandleCommentaryOverwrite(OverwriteResolution resolution, string targetFile,
            Annotation newAnnotation) {
            if(resolution == OverwriteResolution.OverwriteExisting) {
                var replayManager = Object.FindObjectOfType<ReplayManager>();
                var originalMetadata = replayManager.GetMetadata();

                var overlapping = MetadataUtils.GetOverlappingCommentaries(newAnnotation, originalMetadata);
                foreach(var overlappingFileName in overlapping) {
                    BinaryRecordingSerializer.RemoveAnnotation(targetFile, overlappingFileName);
                    var existing = originalMetadata.commentaries.Find(c => c.fileName == overlappingFileName);
                    if(existing != null) originalMetadata.commentaries.Remove(existing);
                }

                AnnotationHelper.Instance.AddAnnotationToRuntimeState(newAnnotation, true);
            }
            else {
                BinaryRecordingSerializer.RemoveAnnotation(targetFile, newAnnotation.fileName);
            }
        }
    }
}