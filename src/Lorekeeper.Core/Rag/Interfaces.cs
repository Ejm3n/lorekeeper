using System.Collections.Generic;

namespace Lorekeeper.Core.Rag
{
    public interface IChunker
    {
        /// <summary>Short stable name used in eval reports, e.g. <c>heading-200</c>.</summary>
        string Name { get; }

        IReadOnlyList<Chunk> Split(LoreDocument document);
    }

    public interface IRetriever
    {
        string Name { get; }

        /// <summary>Best <paramref name="k"/> chunks for the query, highest score first.</summary>
        IReadOnlyList<SearchHit> Search(string query, int k);
    }

    public interface IEmbedder
    {
        int Dimensions { get; }

        /// <summary>Unit-length vector, so cosine similarity is a dot product.</summary>
        float[] Embed(string text);
    }

    public interface ITokenEstimator
    {
        int Estimate(string text);
    }
}
