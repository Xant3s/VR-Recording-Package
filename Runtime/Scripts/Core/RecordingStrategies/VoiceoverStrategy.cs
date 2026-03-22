using System.Threading.Tasks;
using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.UI;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class VoiceoverStrategy : AppendedRecordingStrategy {
        public override RecordingConfiguration Configuration { get; } = RecordingConfiguration.Voiceover;

        public VoiceoverStrategy(ReplayManager replayManager) : base(replayManager) {
        }

        protected override void ApplyAnnotation(Metadata metadata, Annotation annotation) {
            metadata.Voiceovers.Add(annotation);
        }

        protected override async Task OnFinalizeComplete(Annotation annotation) {
            var targetFile = replayManager.GetLoadedFilePath();
            var originalMetadata = replayManager.GetMetadata();
            var hasOverlap = MetadataUtils.CheckHasOverlap(annotation, originalMetadata);

            if(hasOverlap) {
                var fileOverwriteDialog = Object.FindObjectOfType<FileOverwriteDialog>();
                var resolution = await fileOverwriteDialog.ShowDialogAsync("A voice-over already exists at this time. Overwrite?");
                await HandleVoiceoverOverwrite(resolution, targetFile, annotation);
            }
            else {
                await AnnotationHelper.Instance.AddAnnotationToRuntimeState(annotation, true);
            }

            await replayManager.RefreshMetadata();
        }

        private async Task HandleVoiceoverOverwrite(FileOverwriteDialog.OverwriteResolution resolution, string targetFile, Annotation newAnnotation) {
            if(resolution == FileOverwriteDialog.OverwriteResolution.OverwriteExisting) {
                var metadata = replayManager.GetMetadata();
                var overlapping = MetadataUtils.GetOverlappingVoiceovers(newAnnotation, metadata);
                await AnnotationRemover.RemoveAnnotations(targetFile, overlapping);
                await AnnotationHelper.Instance.AddAnnotationToRuntimeState(newAnnotation, true);
            }
            else {
                await AnnotationRemover.RemoveAnnotation(targetFile, newAnnotation.streamId);
            }
        }
    }
}