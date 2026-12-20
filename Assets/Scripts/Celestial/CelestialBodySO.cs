using System;
using PQS.Mods;
using UnityEngine;

namespace Celestial {
    [CreateAssetMenu(fileName = "CelestialBodySO_", menuName = "Celestial Body", order = 0)]
    public class CelestialBodySO : ScriptableObject {
        [Header("General")] public string Name;
        public float Radius;
        public NoiseMod[] NoiseMods;
        [Header("Terrain")] public Gradient TerrainGradient;
        public Gradient SlopeGradient;
        public Vector2 Smoothstep;

        public void OnValidate() {
            if (!Application.isPlaying) {
                return;
            }

            ValidateSO?.Invoke();
        }

        public event Action ValidateSO;
    }
}