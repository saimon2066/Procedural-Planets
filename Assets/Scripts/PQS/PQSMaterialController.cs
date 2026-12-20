using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Celestial;
using PQS.Mods;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace PQS {
    public class PQSMaterialController {
        private const int _GRADIENT_RESOLUTION = 128;

        private static readonly int _terrainTextureID = Shader.PropertyToID("_TerrainTexture");
        private static readonly int _slopeTextureID = Shader.PropertyToID("_SlopeTexture");
        private static readonly int _smoothstepID = Shader.PropertyToID("_Smoothstep");
        private static readonly int _elevationMinMaxID = Shader.PropertyToID("_ElevationMinMax");

        private static readonly int _minMaxBufferID = Shader.PropertyToID("MinMaxBuffer");
        private static readonly int _noiseModBufferID = Shader.PropertyToID("NoiseModBuffer");
        private static readonly int _paramsCBufferID = Shader.PropertyToID("Params");

        public readonly Material TerrainMaterial = new Material(PQSManager.Instance.TerrainShader);

        private readonly CelestialBodySO _celestialBodySO;
        private readonly Texture2D _slopeTexture = new Texture2D(_GRADIENT_RESOLUTION, 1);
        private readonly Texture2D _terrainTexture = new Texture2D(_GRADIENT_RESOLUTION, 1);

        [StructLayout(LayoutKind.Sequential)]
        private struct Params {
            public int NoiseModCount, SampleCount;
            public float CelestialRadius;
        }

        public PQSMaterialController(CelestialBodySO celestialBodySO) {
            _celestialBodySO = celestialBodySO;

            SetMaterial();
        }

        private static Color[] GetColorsFromGradient(Gradient gradient, int resolution = _GRADIENT_RESOLUTION) {
            Color[] colors = new Color[resolution];
            for (int i = 0; i < resolution; i++) {
                colors[i] = gradient.Evaluate(i / (resolution - 1f));
            }

            return colors;
        }

        public void SetMaterial() {
            Color[] terrain = GetColorsFromGradient(_celestialBodySO.TerrainGradient);
            _terrainTexture.SetPixels(terrain);
            _terrainTexture.Apply();

            Color[] slope = GetColorsFromGradient(_celestialBodySO.SlopeGradient);
            _slopeTexture.SetPixels(slope);
            _slopeTexture.Apply();

            TerrainMaterial.SetTexture(_terrainTextureID, _terrainTexture);
            TerrainMaterial.SetTexture(_slopeTextureID, _slopeTexture);
            TerrainMaterial.SetVector(_smoothstepID, _celestialBodySO.Smoothstep);

            ApproximateAndSetElevationMinMax();
        }

        private void ApproximateAndSetElevationMinMax() {
            NativeArray<int> minMax = new NativeArray<int>(2, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            minMax[0] = int.MaxValue;
            minMax[1] = int.MinValue;

            ComputeBuffer minMaxBuffer = new ComputeBuffer(2, sizeof(int));
            minMaxBuffer.SetData(minMax);

            minMax.Dispose();

            int noiseModCount = _celestialBodySO.NoiseMods.Length;
            ComputeBuffer noiseModBuffer = new ComputeBuffer(Mathf.Max(noiseModCount, 1), Unsafe.SizeOf<NoiseMod>());
            noiseModBuffer.SetData(_celestialBodySO.NoiseMods);

            GraphicsBuffer paramsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Constant, 1, Unsafe.SizeOf<Params>());
            NativeArray<Params> paramsArray = new NativeArray<Params>(1, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            paramsArray[0] = new Params {
                NoiseModCount = noiseModCount,
                SampleCount = PQSManager.MIN_MAX_SAMPLE_COUNT,
                CelestialRadius = _celestialBodySO.Radius
            };
            paramsBuffer.SetData(paramsArray);
            paramsArray.Dispose();

            ComputeShader cs = PQSManager.Instance.MinMaxCS;
            int main = cs.FindKernel("CSMain");

            cs.SetBuffer(main, _minMaxBufferID, minMaxBuffer);
            cs.SetBuffer(main, _noiseModBufferID, noiseModBuffer);
            cs.SetConstantBuffer(_paramsCBufferID, paramsBuffer, 0, Unsafe.SizeOf<Params>());

            int mainGroup = Mathf.CeilToInt(PQSManager.MIN_MAX_SAMPLE_COUNT / 64f);
            cs.Dispatch(main, mainGroup, 1, 1);

            AsyncGPUReadback.Request(minMaxBuffer, minMaxRequest => {
                if (minMaxRequest.hasError) {
                    minMaxBuffer.Dispose();
                    noiseModBuffer.Dispose();
                    paramsBuffer.Dispose();

                    return;
                }

                NativeArray<int> data = minMaxRequest.GetData<int>();

                float min = data[0] / PQSUtils.QUANTIZE_VALUE;
                float max = data[1] / PQSUtils.QUANTIZE_VALUE;

                TerrainMaterial.SetVector(_elevationMinMaxID, new Vector2(min, max));

                data.Dispose();
                minMaxBuffer.Dispose();
                noiseModBuffer.Dispose();
                paramsBuffer.Dispose();
            });
        }
    }
}