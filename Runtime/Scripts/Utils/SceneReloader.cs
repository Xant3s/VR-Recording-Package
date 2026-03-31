using System;
using System.Threading.Tasks;
using UnityEngine.SceneManagement;
using System.Collections;
using UnityEngine;

namespace VRRecorder.Utils {
    // For testing only. In production, use the femtoPro savegame feature.
    public class SceneReloader : SavegameManagerPort {
        public override string CreateSavegame(Action callback = null) {
            callback?.Invoke();
            return "fakeSaveId";
        }

        public override Task<byte[]> GetSavegameBytes(string id) {
            return Task.FromResult(Array.Empty<byte>());
        }

        public override void LoadSaveFromBytes(byte[] data, Action callback = null) {
            StartCoroutine(ReloadLastLoadedScene(callback));
        }

        private IEnumerator ReloadLastLoadedScene(Action callback = null) {
            var count = SceneManager.sceneCount;
            if(count == 0) yield break;
            var lastScene = SceneManager.GetSceneAt(count - 1);
            if(!lastScene.isLoaded) yield break;
            var lastName = lastScene.name;

            var unloadOp = SceneManager.UnloadSceneAsync(lastScene);
            if(unloadOp == null) yield break;
            yield return unloadOp;

            var loadOp = SceneManager.LoadSceneAsync(lastName, LoadSceneMode.Additive);
            if(loadOp == null) yield break;
            yield return loadOp;
            yield return new WaitForEndOfFrame(); // Let the objects initialize in the new scene.
            yield return new WaitForEndOfFrame(); // Give it another frame so all objects are for sure ready.

            callback?.Invoke();
        }
    }
}