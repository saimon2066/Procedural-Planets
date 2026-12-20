using System;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Game.Input {
    [AutoStaticsCleanup]
    public partial class InputManager : MonoBehaviour {
        [NonSerialized] public IAAMain Inputs;
        public static InputManager Instance { get; private set; }

        private void Awake() {
            if (Instance == null) {
                Instance = this;
            }

            Inputs = new IAAMain();
        }

        private void OnEnable() {
            Inputs.Enable();
        }

        private void OnDisable() {
            Inputs.Disable();
        }
    }
}