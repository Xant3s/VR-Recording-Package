using System;
using UnityEngine;

namespace VRRecorder {
    public abstract class SavegameManagerAdapter : MonoBehaviour {
        public abstract string CreateSavegame(Action callback = null);
        public abstract byte[] GetSavegameBytes(string id);
        public abstract void LoadSaveFromBytes(byte[] data, Action callback = null);
    }
}