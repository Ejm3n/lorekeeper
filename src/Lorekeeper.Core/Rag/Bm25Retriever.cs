using System;
using System.Collections.Generic;
using System.Linq;

namespace Lorekeeper.Core.Rag
{
    /// <summary>
    /// Okapi BM25 over an inverted index.
    /// score(d, q) = sum over t in q of idf(t) * tf(t,d) * (k1 + 1) / (tf(t,d) + k1 * (1 - b + b * |d| / avgdl))
    /// with the non-negative idf(t) = ln(1 + (N - df + 0.5) / (df + 0.5)).
    /// Exact term matching makes it strong on names (places, characters, items), which is most of lore.
    /// </summary>
    public sealed class Bm25Retriever : IRetriever
    {
        private readonly IReadOnlyList<Chunk> _chunks;
        private readonly double _k1;
        private readonly double _b;
        private readonly Dictionary<string, List<Posting>> _postings = new Dictionary<string, List<Posting>>(StringComparer.Ordinal);
        private readonly int[] _lengths;
        private readonly double _averageLength;

        public Bm25Retriever(IReadOnlyList<Chunk> chunks, double k1 = 1.2, double b = 0.75)
        {
            _chunks = chunks ?? throw new ArgumentNullException(nameof(chunks));
            _k1 = k1;
            _b = b;
            _lengths = new int[chunks.Count];

            for (var i = 0; i < chunks.Count; i++)
            {
                var terms = TextAnalyzer.Tokenize(chunks[i].Text);
                _lengths[i] = terms.Count;
                foreach (var group in terms.GroupBy(t => t, StringComparer.Ordinal))
                {
                    if (!_postings.TryGetValue(group.Key, out var list))
                    {
                        list = new List<Posting>();
                        _postings.Add(group.Key, list);
                    }

                    list.Add(new Posting(i, group.Count()));
                }
            }

            _averageLength = chunks.Count == 0 ? 0 : _lengths.Average();
        }

        public string Name => "bm25";

        public IReadOnlyList<SearchHit> Search(string query, int k)
        {
            var scores = new Dictionary<int, double>();
            var n = _chunks.Count;
            foreach (var term in TextAnalyzer.Tokenize(query).Distinct(StringComparer.Ordinal))
            {
                if (!_postings.TryGetValue(term, out var postings))
                {
                    continue;
                }

                var df = postings.Count;
                var idf = Math.Log(1 + ((n - df + 0.5) / (df + 0.5)));
                foreach (var posting in postings)
                {
                    var tf = posting.TermFrequency;
                    var norm = _k1 * (1 - _b + (_b * _lengths[posting.Chunk] / _averageLength));
                    var contribution = idf * tf * (_k1 + 1) / (tf + norm);
                    scores.TryGetValue(posting.Chunk, out var current);
                    scores[posting.Chunk] = current + contribution;
                }
            }

            var top = new TopK<int>(Math.Max(1, k), (a, b) => string.CompareOrdinal(_chunks[a].Id, _chunks[b].Id));
            foreach (var pair in scores)
            {
                top.Offer(pair.Value, pair.Key);
            }

            return top.ToSortedList().Select(p => new SearchHit(_chunks[p.Value], p.Key)).ToList();
        }

        private readonly struct Posting
        {
            public Posting(int chunk, int termFrequency)
            {
                Chunk = chunk;
                TermFrequency = termFrequency;
            }

            public int Chunk { get; }

            public int TermFrequency { get; }
        }
    }
}
