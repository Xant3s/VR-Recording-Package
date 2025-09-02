using System;
using UnityEngine;

namespace VRRecorder {
    public abstract class SavegameManagerAdapter : MonoBehaviour {
        public abstract string CreateSavegame(Action callback = null);
        public abstract void LoadSave(string id, Action callback = null);
    }
}