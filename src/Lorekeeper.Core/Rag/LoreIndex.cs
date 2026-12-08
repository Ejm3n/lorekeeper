using System;
using System.Collections.Generic;
using System.Linq;

namespace Lorekeeper.Core.Rag
{
    /// <summary>
    /// The production retrieval setup, defined in one place for the game, the evals and the MCP server.
    /// ADR-0003 records why it is "paragraph-packed heading chunks + BM25": on our lore that config ties
    /// for the best Recall@3 and injects the fewest tokens; the hashing-vector and hybrid variants did not
    /// earn their extra cost (see evals/results/retrieval.md, which also checks this config as a CI gate).
    /// </summary>
    public static class LoreIndex
    {
        public const int ChunkTokens = 64;

        public static IChunker CreateChunker() => new HeadingChunker(HeuristicTokenEstimator.Instance, ChunkTokens);

        public static IRetriever CreateRetriever(IReadOnlyList<Chunk> chunks) => new Bm25Retriever(chunks);

        public static IReadOnlyList<Chunk> Chunk(IEnumerable<LoreDocument> documents, IChunker chunker)
        {
            if (documents == null)
            {
                throw new ArgumentNullException(nameof(documents));
            }

            if (chunker == null)
            {
                throw new ArgumentNullException(nameof(chunker));
            }

            return documents.SelectMany(chunker.Split).ToList();
        }

        public static IRetriever Build(IEnumerable<LoreDocument> documents) => CreateRetriever(Chunk(documents, CreateChunker()));
    }
}
