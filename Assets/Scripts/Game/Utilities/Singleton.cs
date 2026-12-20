using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Game.Utilities {
    [AutoStaticsCleanup]
    public abstract partial class Singleton<T> : MonoBehaviour where T : Singleton<T> {
        public static T Instance { get; private set; }

        protected virtual void Awake() {
            if (Instance == null) {
                Instance = (T)this;
            }
            else {
                Debug.LogWarning($"A singleton of type {typeof(T)} already exists in the scene!");
            }
        }
    }
}