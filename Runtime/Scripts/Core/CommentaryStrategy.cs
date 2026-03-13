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
                fileOverwriteDialog.ShowDialog(async (resolution) => {
                    await HandleCommentaryOverwriteAsync(resolution, targetFile, annotation);
                });
            }
            else {
                await AnnotationHelper.Instance.AddAnnotationToRuntimeState(annotation, true);
            }

            await replayManager.RefreshMetadata();
        }

        private static async Task HandleCommentaryOverwriteAsync(OverwriteResolution resolution, string targetFile,
            Annotation newAnnotation) {
            if(resolution == OverwriteResolution.OverwriteExisting) {
                var replayManager = Object.FindObjectOfType<ReplayManager>();
                var originalMetadata = replayManager.GetMetadata();

                var overlapping = MetadataUtils.GetOverlappingCommentaries(newAnnotation, originalMetadata);
                foreach(var overlappingId in overlapping) {
                    BinaryRecordingSerializer.RemoveAnnotation(targetFile, overlappingId);
                    var existing = originalMetadata.commentaries.Find(c => c.streamId == overlappingId);
                    if(existing != null) originalMetadata.commentaries.Remove(existing);
                }

                await AnnotationHelper.Instance.AddAnnotationToRuntimeState(newAnnotation, true);
            }
            else {
                BinaryRecordingSerializer.RemoveAnnotation(targetFile, newAnnotation.streamId);
            }
        }
    }
}