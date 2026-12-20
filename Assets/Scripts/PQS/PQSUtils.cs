using PQS.Mods;

namespace PQS {
    public static class PQSUtils {
        public const float QUANTIZE_VALUE = 1000000f;

        public const int EMPTY = -1;

        public static int GetModCount<T>(T[] mods) where T : struct, IMod {
            int count = EMPTY;
            if (mods.Length > 0) {
                count = mods.Length;
            }

            return count;
        }
    }
}