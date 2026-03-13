using System.Threading.Tasks;
using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.UI;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class CommentaryStrategy : AppendedRecordingStrategy {
        public override RecordingConfiguration Configuration { get; } = RecordingConfiguration.Commentary;

        public CommentaryStrategy(ReplayManager replayManager) : base(replayManager) {
        }

        protected override void ApplyAnnotation(Metadata metadata, Annotation annotation) {
            metadata.commentaries.Add(annotation);
        }

        protected override string GetStreamId(Metadata metadata) {
            return $"commentary_{metadata.commentaries.Count + 1}";
        }

        protected override async Task OnFinalizeComplete(Annotation annotation) {
            var targetFile = replayManager.GetLoadedFilePath();
            var originalMetadata = replayManager.GetMetadata();
            var hasOverlap = MetadataUtils.CheckHasOverlap(annotation, originalMetadata);

            if(hasOverlap) {
                var fileOverwriteDialog = Object.FindObjectOfType<FileOverwriteDialog>();
                var resolution = await fileOverwriteDialog.ShowDialogAsync();
                await HandleCommentaryOverwrite(resolution, targetFile, annotation);
            }
            else {
                await AnnotationHelper.Instance.AddAnnotationToRuntimeState(annotation, true);
            }

            await replayManager.RefreshMetadata();
        }

        private async Task HandleCommentaryOverwrite(FileOverwriteDialog.OverwriteResolution resolution, string targetFile, Annotation newAnnotation) {
            if(resolution == FileOverwriteDialog.OverwriteResolution.OverwriteExisting) {
                var metadata = replayManager.GetMetadata();
                var overlapping = MetadataUtils.GetOverlappingCommentaries(newAnnotation, metadata);
                AnnotationRemover.RemoveAnnotations(targetFile, overlapping);
                await AnnotationHelper.Instance.AddAnnotationToRuntimeState(newAnnotation, true);
            }
            else {
                AnnotationRemover.RemoveAnnotation(targetFile, newAnnotation.streamId);
            }
        }
    }
}