using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using PQS.Mods;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace PQS {
    public class PQSChunk {
        private const int _QUAD_COUNT_PER_AXIS = PQSManager.GLOBAL_RESOLUTION - 1;
        private const int _CENTER_QUAD_COUNT_PER_AXIS = _QUAD_COUNT_PER_AXIS - 2;
        private const int _QUAD_COUNT = _QUAD_COUNT_PER_AXIS * _QUAD_COUNT_PER_AXIS;
        private const int _VERTEX_COUNT = PQSManager.GLOBAL_RESOLUTION * PQSManager.GLOBAL_RESOLUTION;
        private const int _TRIANGLE_COUNT = _QUAD_COUNT * 6;

        private const int _FLOAT_SIZE = sizeof(float);
        private const int _FLOAT3_SIZE = _FLOAT_SIZE * 3;
        private const int _INT_SIZE = sizeof(int);
        private const int _INT3_SIZE = _INT_SIZE * 3;
        private const int _NOISE_MOD_SIZE = _INT_SIZE * 6 + _FLOAT_SIZE * 7;

        private static readonly int _positionBufferID = Shader.PropertyToID("PositionBuffer");
        private static readonly int _triangleBufferID = Shader.PropertyToID("TriangleBuffer");
        private static readonly int _noiseModBufferID = Shader.PropertyToID("NoiseModBuffer");
        private static readonly int _normalBufferID = Shader.PropertyToID("NormalBuffer");
        private static readonly int _quantizedNormalBufferID = Shader.PropertyToID("QuantizedNormalBuffer");
        private static readonly int _localToWorldMatrixID = Shader.PropertyToID("LocalToWorldMatrix");
        private static readonly int _localUpID = Shader.PropertyToID("LocalUp");
        private static readonly int _localRightID = Shader.PropertyToID("LocalRight");
        private static readonly int _localBackID = Shader.PropertyToID("LocalBack");
        private static readonly int _localPositionID = Shader.PropertyToID("LocalPosition");
        private static readonly int _localScaleID = Shader.PropertyToID("LocalScale");
        private static readonly int _radiusID = Shader.PropertyToID("CelestialRadius");
        private static readonly int _resolutionID = Shader.PropertyToID("Resolution");
        private static readonly int _quadCountPerAxisID = Shader.PropertyToID("QuadCountPerAxis");
        private static readonly int _centerQuadCountPerAxisID = Shader.PropertyToID("CenterQuadCountPerAxis");
        private static readonly int _vertexCountID = Shader.PropertyToID("VertexCount");
        private static readonly int _triangleCountID = Shader.PropertyToID("TriangleCount");
        private static readonly int _noiseModsCountID = Shader.PropertyToID("NoiseModCount");

        private static readonly int _mainGroup = Mathf.CeilToInt(PQSManager.GLOBAL_RESOLUTION / 16f);
        private static readonly int _triangleGroup = Mathf.CeilToInt(_TRIANGLE_COUNT / 64f);
        private static readonly int _brimGroup = Mathf.CeilToInt(_VERTEX_COUNT / 64f);

        [StructLayout(LayoutKind.Sequential)]
        private struct Params {
            public LocalData LocalData;

            public Matrix4x4 LocalToWorldMatrix;
            public float CelestialRadius;

            public int Resolution;
            public int QuadCountPerAxis, CenterQuadCountPerAxis;
            public int VertexCount, TriangleCount, NoiseModCount;
        }

        public readonly int DetailLevel;

        public readonly GameObject GameObject;
        public readonly MeshFilter MeshFilter;
        public readonly MeshRenderer MeshRenderer;
        public readonly PQSChunk Parent;

        private readonly List<PQSChunk> _children = new List<PQSChunk>();
        private readonly LocalData _localData;

        private readonly Mesh _mesh;
        private readonly Action _meshGenerated;
        private readonly ComputeBuffer _noiseModBuffer;

        private readonly int _noiseModCount;
        private readonly ComputeBuffer _normalBuffer = new ComputeBuffer(_VERTEX_COUNT, _FLOAT3_SIZE);
        private readonly ComputeBuffer _positionBuffer = new ComputeBuffer(_VERTEX_COUNT, _FLOAT3_SIZE);
        private readonly ComputeBuffer _quantizedNormalBuffer = new ComputeBuffer(_VERTEX_COUNT, _INT3_SIZE);
        private readonly ComputeBuffer _triangleBuffer = new ComputeBuffer(_TRIANGLE_COUNT, _INT_SIZE);

        private readonly List<PQSChunk> _siblings = new List<PQSChunk>();

        private readonly PQSTerrain _terrain;

        public PQSChunk(PQSTerrain terrain, LocalData localData, PQSChunk parent = null, int detailLevel = 0, Action meshGenerated = null) {
            _terrain = terrain;
            _localData = localData;
            Parent = parent;
            DetailLevel = detailLevel;
            _meshGenerated = meshGenerated;

            IsActive = true;
            _terrain.Chunks.Add(this);
            Parent?._children.Add(this);

            GameObject = new GameObject {
                name = $"Chunk_{DetailLevel}_{_localData}",
                transform = { parent = _terrain.transform }
            };
            MeshRenderer = GameObject.AddComponent<MeshRenderer>();
            MeshFilter = GameObject.AddComponent<MeshFilter>();

            _mesh = new Mesh {
                name = "PQSChunk mesh"
            };
            MeshFilter.mesh = _mesh;
            MeshRenderer.material = _terrain.MaterialController.TerrainMaterial;

            _noiseModCount = _terrain.CelestialBodySO.NoiseMods.Length;
            _noiseModBuffer = new ComputeBuffer(Mathf.Max(_noiseModCount, 1), _NOISE_MOD_SIZE);
            _noiseModBuffer.SetData(_terrain.CelestialBodySO.NoiseMods);

            Generate();

            if (DetailLevel < PQSManager.MIN_DETAIL_LEVEL) {
                Split();
            }
        }

        public bool IsActive { get; private set; }

        public int ChildrenCount => _children.Count;

        public void Generate() {
            Mesh.MeshDataArray meshDataArray = Mesh.AllocateWritableMeshData(1);
            Mesh.MeshData meshData = meshDataArray[0];

            NativeArray<VertexAttributeDescriptor> vertexAttributes =
                new NativeArray<VertexAttributeDescriptor>(2, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            vertexAttributes[0] =
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3, 0);
            vertexAttributes[1] =
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3, 1);

            meshData.SetVertexBufferParams(_VERTEX_COUNT, vertexAttributes);
            vertexAttributes.Dispose();
            meshData.SetIndexBufferParams(_TRIANGLE_COUNT, IndexFormat.UInt32);

            NativeArray<float3> positions = meshData.GetVertexData<float3>(0);
            NativeArray<float3> normals = meshData.GetVertexData<float3>(1);
            NativeArray<uint> triangles = meshData.GetIndexData<uint>();

            NativeArray<int3> quantizedNormals = new NativeArray<int3>(_VERTEX_COUNT, Allocator.Temp, NativeArrayOptions.ClearMemory);
            _quantizedNormalBuffer.SetData(quantizedNormals);
            quantizedNormals.Dispose();

            _positionBuffer.SetData(positions);
            _normalBuffer.SetData(normals);
            _triangleBuffer.SetData(triangles);

            ComputeShader cs = PQSManager.Instance.ChunkCS;
            int mainKernel = cs.FindKernel("Main");
            int normalKernel = cs.FindKernel("Normal");
            int brimKernel = cs.FindKernel("Brim");

            cs.SetBuffer(mainKernel, _positionBufferID, _positionBuffer);
            cs.SetBuffer(mainKernel, _triangleBufferID, _triangleBuffer);
            cs.SetBuffer(mainKernel, _noiseModBufferID, _noiseModBuffer);

            cs.SetBuffer(normalKernel, _positionBufferID, _positionBuffer);
            cs.SetBuffer(normalKernel, _triangleBufferID, _triangleBuffer);
            cs.SetBuffer(normalKernel, _normalBufferID, _normalBuffer);
            cs.SetBuffer(normalKernel, _quantizedNormalBufferID, _quantizedNormalBuffer);

            cs.SetBuffer(brimKernel, _positionBufferID, _positionBuffer);
            cs.SetBuffer(brimKernel, _normalBufferID, _normalBuffer);
            cs.SetBuffer(brimKernel, _quantizedNormalBufferID, _quantizedNormalBuffer);

            cs.SetMatrix(_localToWorldMatrixID, _terrain.transform.localToWorldMatrix);

            cs.SetVector(_localUpID, _localData.Up);
            cs.SetVector(_localRightID, _localData.Right);
            cs.SetVector(_localBackID, _localData.Back);
            cs.SetVector(_localPositionID, _localData.Position);
            cs.SetFloat(_localScaleID, _localData.Scale);

            cs.SetFloat(_radiusID, _terrain.CelestialBodySO.Radius);

            cs.SetInt(_resolutionID, PQSManager.GLOBAL_RESOLUTION);
            cs.SetInt(_quadCountPerAxisID, _QUAD_COUNT_PER_AXIS);
            cs.SetInt(_centerQuadCountPerAxisID, _CENTER_QUAD_COUNT_PER_AXIS);
            cs.SetInt(_vertexCountID, _VERTEX_COUNT);
            cs.SetInt(_triangleCountID, _TRIANGLE_COUNT);
            cs.SetInt(_noiseModsCountID, _noiseModCount);

            cs.Dispatch(mainKernel, _mainGroup, _mainGroup, 1);
            cs.Dispatch(normalKernel, _triangleGroup, 1, 1);
            cs.Dispatch(brimKernel, _brimGroup, 1, 1);

            AsyncGPUReadback.Request(_positionBuffer, positionRequest => {
                if (positionRequest.hasError || !IsActive) {
                    meshDataArray.Dispose();
                    _positionBuffer.Dispose();
                    _normalBuffer.Dispose();
                    _triangleBuffer.Dispose();
                    _quantizedNormalBuffer.Dispose();
                    _noiseModBuffer.Dispose();

                    return;
                }

                positionRequest.GetData<float3>().CopyTo(positions);

                AsyncGPUReadback.Request(_normalBuffer, normalRequest => {
                    if (normalRequest.hasError || !IsActive) {
                        meshDataArray.Dispose();
                        _positionBuffer.Dispose();
                        _normalBuffer.Dispose();
                        _triangleBuffer.Dispose();
                        _quantizedNormalBuffer.Dispose();
                        _noiseModBuffer.Dispose();

                        return;
                    }

                    normalRequest.GetData<float3>().CopyTo(normals);

                    AsyncGPUReadback.Request(_triangleBuffer, triangleRequest => {
                        if (triangleRequest.hasError || !IsActive) {
                            meshDataArray.Dispose();
                            _positionBuffer.Dispose();
                            _normalBuffer.Dispose();
                            _triangleBuffer.Dispose();
                            _quantizedNormalBuffer.Dispose();
                            _noiseModBuffer.Dispose();

                            return;
                        }

                        triangleRequest.GetData<uint>().CopyTo(triangles);

                        if (_mesh != null) {
                            meshData.subMeshCount = 1;
                            meshData.SetSubMesh(0, new SubMeshDescriptor(0, _TRIANGLE_COUNT),
                                MeshUpdateFlags.DontRecalculateBounds);

                            _mesh.Clear();
                            Mesh.ApplyAndDisposeWritableMeshData(meshDataArray, _mesh);
                            _mesh.RecalculateBounds();
                        }
                        else {
                            meshDataArray.Dispose();
                        }

                        _positionBuffer.Dispose();
                        _normalBuffer.Dispose();
                        _triangleBuffer.Dispose();
                        _quantizedNormalBuffer.Dispose();
                        _noiseModBuffer.Dispose();

                        _meshGenerated?.Invoke();
                    });
                });
            });
        }

        public void Split() {
            if (DetailLevel >= PQSManager.MAX_DETAIL_LEVEL || !IsActive) {
                return;
            }

            int left = 4;

            Vector2[] offsets = { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            foreach (Vector2 offset in offsets) {
                float scale = _localData.Scale / 2f;
                Vector2 position = _localData.Position + offset * scale;

                LocalData localData = new LocalData(_localData.Up, position, scale);
                PQSChunk parent = this;
                int detailLevel = DetailLevel + 1;

                new PQSChunk(_terrain, localData, parent, detailLevel, () => {
                    left--;

                    if (left == 0) {
                        Disable();
                    }
                });
            }

            foreach (PQSChunk child in _children) {
                child._siblings.AddRange(_children);
                child._siblings.Remove(child);
            }
        }

        public void Merge() {
            if (DetailLevel <= PQSManager.MIN_DETAIL_LEVEL || !IsActive || _siblings.Any(sibling => sibling._children.Count > 0)) {
                return;
            }

            foreach (PQSChunk sibling in _siblings) {
                sibling.Destroy();
            }

            Parent.Enable();
            Destroy();
        }

        private void Destroy() {
            IsActive = false;
            Object.Destroy(GameObject);
            Object.Destroy(_mesh);
            _terrain.Chunks.Remove(this);
            Parent._children.Remove(this);
        }

        private void Disable() {
            if (!IsActive) {
                return;
            }

            IsActive = false;
            GameObject.SetActive(false);
        }

        private void Enable() {
            if (IsActive) {
                return;
            }

            IsActive = true;
            GameObject.SetActive(true);
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct LocalData {
            public readonly Vector3 Up;
            public readonly Vector3 Right;
            public readonly Vector3 Back;

            public readonly Vector2 Position;
            public readonly float Scale;

            public LocalData(Vector3 up, Vector2 position = default, float scale = 1f) {
                Up = up;
                Position = position;
                Scale = scale;

                Right = new Vector3(Up.y, Up.z, Up.x);
                Back = Vector3.Cross(Up, Right);
            }
        }
    }
}