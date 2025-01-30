using UnityEngine;
using System.Collections.Generic;
#if UNITY_EDITOR
using UnityEditor;
#endif


namespace VRRecorder {
	public class RuntimeUnityAnimationRecorder : Recorder {
		public string savePath;
		public string fileName;

		// use it when save multiple files
		private int fileIndex;

		public bool showLogGUI;
		private string logMessage = "";

		public bool recordLimitedFrames;
		public int recordFrames = 1000;
		private int frameIndex;

		public bool changeTimeScale;
		public float timeScaleOnStart;
		public float timeScaleOnRecord = 1.0f;

		public bool recordBlendShape;


		private Transform[] recordObjs;
		private SkinnedMeshRenderer[] blendShapeObjs;
		private UnityObjectAnimation[] objRecorders;
		private List<UnityBlendShapeAnimation> blendShapeRecorders;

		private bool isStart;
		private float nowTime;

		private void Start() {
			SetupRecorders();
		}

		private void SetupRecorders() {
			recordObjs = gameObject.GetComponentsInChildren<Transform>();
			objRecorders = new UnityObjectAnimation[recordObjs.Length];
			blendShapeRecorders = new List<UnityBlendShapeAnimation>();

			frameIndex = 0;
			nowTime = 0.0f;

			for(var i = 0; i < recordObjs.Length; i++) {
				var path =
					AnimationRecorderHelper.GetTransformPathName(transform,
						recordObjs[i]);
				objRecorders[i] = new UnityObjectAnimation(path, recordObjs[i]);

				// check if theres blendShape
				if(recordBlendShape) {
					if(recordObjs[i].GetComponent<SkinnedMeshRenderer>()) {
						var tempSkinMeshRenderer = recordObjs[i]
							.GetComponent<SkinnedMeshRenderer>();

						// there is blendShape exist
						if(tempSkinMeshRenderer.sharedMesh.blendShapeCount >
						   0) {
							blendShapeRecorders.Add(
								new UnityBlendShapeAnimation(path,
									tempSkinMeshRenderer));
						}
					}
				}
			}

			if(changeTimeScale)
				Time.timeScale = timeScaleOnStart;
		}

		public override void RecordFrame() {
			if(!isStart) return;
			
			nowTime += Time.deltaTime;

			foreach(var objectAnimation in objRecorders) {
				objectAnimation.AddFrame(nowTime);
			}

			if(recordBlendShape) {
				foreach(var blendShapeAnimation in blendShapeRecorders) {
					blendShapeAnimation.AddFrame(nowTime);
				}
			}
		}

		public override void StartRecording() {
			CustomDebug("Start Recorder");
			isStart = true;
			Time.timeScale = timeScaleOnRecord;
		}


		public override void StopRecording() {
			CustomDebug("End Record, generating .anim file");
			isStart = false;

			ExportAnimationClip();
			ResetRecorder();
		}

		private void ResetRecorder() {
			SetupRecorders();
		}


		private void FixedUpdate() {
			if(isStart) {
				if(recordLimitedFrames) {
					if(frameIndex < recordFrames) {
						for(var i = 0; i < objRecorders.Length; i++) {
							objRecorders[i].AddFrame(nowTime);
						}

						++frameIndex;
					}
					else {
						isStart = false;
						ExportAnimationClip();
						CustomDebug("Recording Finish, generating .anim file");
					}
				}
			}
		}

		private void OnGUI() {
			if(showLogGUI)
				GUILayout.Label(logMessage);
		}

		private void ExportAnimationClip() {
			var exportFilePath = savePath + fileName;

			// if record multiple files when run
			if(fileIndex != 0)
				exportFilePath += "-" + fileIndex + ".anim";
			else
				exportFilePath += ".anim";


			var clip = new AnimationClip();
			clip.name = fileName;

			for(var i = 0; i < objRecorders.Length; i++) {
				var curves = objRecorders[i].curves;

				for(var x = 0; x < curves.Length; x++) {
					clip.SetCurve(objRecorders[i].pathName, typeof(Transform),
						curves[x].propertyName, curves[x].animCurve);
				}
			}

			if(recordBlendShape) {
				for(var i = 0; i < blendShapeRecorders.Count; i++) {
					var curves = blendShapeRecorders[i].curves;

					for(var x = 0; x < curves.Length; x++) {
						clip.SetCurve(blendShapeRecorders[i].pathName,
							typeof(SkinnedMeshRenderer), curves[x].propertyName,
							curves[x].animCurve);
					}
				}
			}

			clip.EnsureQuaternionContinuity();
#if UNITY_EDITOR
			AssetDatabase.CreateAsset(clip, exportFilePath);
#endif

			CustomDebug(".anim file generated to " + exportFilePath);
			fileIndex++;
		}

		private void CustomDebug(string message) {
			if(showLogGUI)
				logMessage = message;
			else
				Debug.Log(message);
		}
	}
}