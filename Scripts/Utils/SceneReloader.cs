using VRRecorder;

namespace a {
    public class SceneReloader : SavegameManagerAdapter {
        public override string CreateSavegame() {
            return "fakeSaveId";
        }

        public override void LoadSave(string id) {
            ReloadScene();
        }
        
        private void ReloadScene() {
            var currentScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            UnityEngine.SceneManagement.SceneManager.LoadScene(currentScene.name);
        }
    }
}