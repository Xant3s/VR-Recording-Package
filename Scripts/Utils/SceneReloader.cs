using UnityEngine.SceneManagement;
using System.Collections;

namespace VRRecorder.Utils {
    public class SceneReloader : SavegameManagerAdapter {
        public override string CreateSavegame() {
            return "fakeSaveId";
        }

        public override void LoadSave(string id) {
            StartCoroutine(ReloadLastLoadedScene());
        }

        private IEnumerator ReloadLastLoadedScene() {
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
        }
    }
}