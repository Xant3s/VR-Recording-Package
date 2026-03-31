using System;
using System.Threading.Tasks;
using UnityEngine;

namespace VRRecorder {
    public abstract class SavegameManagerPort : MonoBehaviour {
        public abstract string CreateSavegame(Action callback = null);
        public abstract Task<byte[]> GetSavegameBytes(string id);
        public abstract void LoadSaveFromBytes(byte[] data, Action callback = null);
    }
}