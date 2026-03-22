using System.Threading.Tasks;
using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.UI;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class BranchingRecordingStrategy : AppendedRecordingStrategy {
        public override RecordingConfiguration Configuration { get; } = RecordingConfiguration.BranchingRecording;

        public BranchingRecordingStrategy(ReplayManager replayManager) : base(replayManager) {
        }

        protected override void ApplyAnnotation(Metadata metadata, Annotation annotation) {
            metadata.BranchingRecordings.Add(annotation);
        }

        protected override async Task OnFinalizeComplete(Annotation annotation) {
            var targetFile = replayManager.GetLoadedFilePath();
            var originalMetadata = replayManager.GetMetadata();
            var overlappingBranchingRecording = MetadataUtils.TryGetBranchingRecordingThatStartsAtTimestamp(originalMetadata, annotation.timestamp);

            if(overlappingBranchingRecording != null) {
                var fileOverwriteDialog = Object.FindObjectOfType<FileOverwriteDialog>();
                var resolution = await fileOverwriteDialog.ShowDialogAsync("A branching recording already starts here. Overwrite?");
                await HandleBranchingRecordingOverwrite(resolution, targetFile, annotation, overlappingBranchingRecording);
            }
            else {
                await AnnotationHelper.Instance.AddAnnotationToRuntimeState(annotation, false);
            }

            await replayManager.RefreshMetadata();
        }

        private async Task HandleBranchingRecordingOverwrite(FileOverwriteDialog.OverwriteResolution resolution, string targetFile, Annotation newAnnotation, Annotation overlappingAnnotation) {
            if(resolution == FileOverwriteDialog.OverwriteResolution.OverwriteExisting) {
                await AnnotationRemover.RemoveAnnotation(targetFile, overlappingAnnotation.streamId);
                await AnnotationHelper.Instance.AddAnnotationToRuntimeState(newAnnotation, false);
            }
            else {
                await AnnotationRemover.RemoveAnnotation(targetFile, newAnnotation.streamId);
            }
        }
    }
}