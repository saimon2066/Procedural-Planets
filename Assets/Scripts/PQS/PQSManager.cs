using Game;
using Game.Utilities;
using UnityEngine;

namespace PQS {
    public class PQSManager : Singleton<PQSManager> {
        public const int GLOBAL_RESOLUTION = 64;
        public const int MAX_DETAIL_LEVEL = 11;
        public const int MIN_DETAIL_LEVEL = 2;
        public const int MIN_MAX_SAMPLE_COUNT = 262144;

        public Shader TerrainShader;
        public ComputeShader ChunkCS;
        public ComputeShader MinMaxCS;
    }
}