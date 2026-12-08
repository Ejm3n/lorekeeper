using System;
using System.Collections.Generic;
using System.Linq;

namespace Lorekeeper.Core.Rag
{
    /// <summary>
    /// Reciprocal Rank Fusion: score(d) = sum over retrievers of 1 / (k + rank(d)).
    /// It fuses rankings, not raw scores, so BM25 scores and cosine similarities never have
    /// to be put on one scale. k = 60 is the constant from the original RRF paper (Cormack et al., 2009).
    /// </summary>
    public sealed class HybridRetriever : IRetriever
    {
        private readonly IReadOnlyList<IRetriever> _retrievers;
        private readonly int _candidateDepth;
        private readonly int _rrfK;

        public HybridRetriever(IReadOnlyList<IRetriever> retrievers, int candidateDepth = 20, int rrfK = 60)
        {
            _retrievers = retrievers ?? throw new ArgumentNullException(nameof(retrievers));
            if (retrievers.Count == 0)
            {
                throw new ArgumentException("At least one retriever is required.", nameof(retrievers));
            }

            _candidateDepth = candidateDepth;
            _rrfK = rrfK;
        }

        public string Name => "hybrid(" + string.Join("+", _retrievers.Select(r => r.Name)) + ")";

        public IReadOnlyList<SearchHit> Search(string query, int k)
        {
            var fused = new Dictionary<string, double>(StringComparer.Ordinal);
            var chunks = new Dictionary<string, Chunk>(StringComparer.Ordinal);
            foreach (var retriever in _retrievers)
            {
                var hits = retriever.Search(query, Math.Max(k, _candidateDepth));
                for (var rank = 0; rank < hits.Count; rank++)
                {
                    var chunk = hits[rank].Chunk;
                    chunks[chunk.Id] = chunk;
                    fused.TryGetValue(chunk.Id, out var current);
                    fused[chunk.Id] = current + (1.0 / (_rrfK + rank + 1));
                }
            }

            var top = new TopK<string>(Math.Max(1, k), string.CompareOrdinal);
            foreach (var pair in fused)
            {
                top.Offer(pair.Value, pair.Key);
            }

            return top.ToSortedList().Select(p => new SearchHit(chunks[p.Value], p.Key)).ToList();
        }
    }
}
