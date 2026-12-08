using System;
using System.Collections.Generic;
using System.Linq;

namespace Lorekeeper.Core.Rag
{
    /// <summary>
    /// Exact nearest-neighbour search by cosine similarity: O(n * d) per query.
    /// For a few thousand lore chunks that is well under a millisecond; an ANN index (HNSW, IVF)
    /// only pays off around 10^5+ vectors, and then it trades recall for speed.
    /// </summary>
    public sealed class VectorRetriever : IRetriever
    {
        private readonly IReadOnlyList<Chunk> _chunks;
        private readonly IEmbedder _embedder;
        private readonly float[][] _vectors;

        public VectorRetriever(IReadOnlyList<Chunk> chunks, IEmbedder embedder, string name = "vector")
        {
            _chunks = chunks ?? throw new ArgumentNullException(nameof(chunks));
            _embedder = embedder ?? throw new ArgumentNullException(nameof(embedder));
            Name = name;
            _vectors = chunks.Select(c => embedder.Embed(c.Text)).ToArray();
        }

        public string Name { get; }

        public IReadOnlyList<SearchHit> Search(string query, int k)
        {
            var q = _embedder.Embed(query);
            var top = new TopK<int>(Math.Max(1, k), (a, b) => string.CompareOrdinal(_chunks[a].Id, _chunks[b].Id));
            for (var i = 0; i < _vectors.Length; i++)
            {
                top.Offer(Dot(q, _vectors[i]), i);
            }

            return top.ToSortedList().Select(p => new SearchHit(_chunks[p.Value], p.Key)).ToList();
        }

        private static double Dot(float[] a, float[] b)
        {
            double sum = 0;
            for (var i = 0; i < a.Length; i++)
            {
                sum += a[i] * b[i];
            }

            return sum;
        }
    }
}
