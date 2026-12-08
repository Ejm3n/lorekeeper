using System;
using System.Collections.Generic;
using System.Linq;

namespace Lorekeeper.Core.Rag
{
    /// <summary>
    /// The production retrieval setup, built in one place for the game, the evals and the MCP server.
    /// ADR-0003 records why it is "heading-aware chunks + hybrid BM25/hashing" (see evals/results/retrieval.md).
    /// </summary>
    public static class LoreIndex
    {
        public const int ChunkTokens = 160;

        public static IReadOnlyList<Chunk> Chunk(IEnumerable<LoreDocument> documents, IChunker chunker) =>
            documents.SelectMany(chunker.Split).ToList();

        public static IRetriever Build(IEnumerable<LoreDocument> documents)
        {
            if (documents == null)
            {
                throw new ArgumentNullException(nameof(documents));
            }

            var chunks = Chunk(documents, new HeadingChunker(HeuristicTokenEstimator.Instance, ChunkTokens));
            return new HybridRetriever(new IRetriever[]
            {
                new Bm25Retriever(chunks),
                new VectorRetriever(chunks, new HashingEmbedder(), "hashing-512"),
            });
        }
    }
}
