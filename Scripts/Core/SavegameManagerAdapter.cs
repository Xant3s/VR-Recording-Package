using UnityEngine;

namespace VRRecorder {
    public abstract class SavegameManagerAdapter : MonoBehaviour {
        public abstract string CreateSavegame();
        public abstract void LoadSave(string id);
    }
}