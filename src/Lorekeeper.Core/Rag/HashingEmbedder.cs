using System;

namespace Lorekeeper.Core.Rag
{
    /// <summary>
    /// Feature-hashing embedder ("hashing trick"): unigrams and bigrams are hashed with FNV-1a into a
    /// fixed number of buckets, a second hash bit picks the sign (so collisions cancel out on average
    /// instead of piling up), and the vector is L2-normalised.
    /// It needs no model, no network and no vocabulary, so it runs offline in tests, CI and on device.
    /// It is the baseline any neural embedding (served by the gateway) has to beat in the retrieval eval.
    /// </summary>
    public sealed class HashingEmbedder : IEmbedder
    {
        public HashingEmbedder(int dimensions = 512)
        {
            if (dimensions < 8)
            {
                throw new ArgumentOutOfRangeException(nameof(dimensions));
            }

            Dimensions = dimensions;
        }

        public int Dimensions { get; }

        public float[] Embed(string text)
        {
            var vector = new float[Dimensions];
            var terms = TextAnalyzer.Tokenize(text);
            for (var i = 0; i < terms.Count; i++)
            {
                Add(vector, terms[i], 1f);
                if (i + 1 < terms.Count)
                {
                    Add(vector, terms[i] + " " + terms[i + 1], 0.5f);
                }
            }

            Normalize(vector);
            return vector;
        }

        internal static uint Fnv1A(string value)
        {
            const uint offsetBasis = 2166136261;
            const uint prime = 16777619;
            var hash = offsetBasis;
            foreach (var ch in value)
            {
                hash ^= ch;
                hash *= prime;
            }

            return hash;
        }

        private static void Normalize(float[] vector)
        {
            double sum = 0;
            foreach (var x in vector)
            {
                sum += x * x;
            }

            if (sum <= 0)
            {
                return;
            }

            var inv = (float)(1 / Math.Sqrt(sum));
            for (var i = 0; i < vector.Length; i++)
            {
                vector[i] *= inv;
            }
        }

        private void Add(float[] vector, string feature, float weight)
        {
            var hash = Fnv1A(feature);
            var bucket = (int)(hash % (uint)Dimensions);
            var sign = (hash & 0x80000000u) == 0 ? 1f : -1f;
            vector[bucket] += sign * weight;
        }
    }
}
