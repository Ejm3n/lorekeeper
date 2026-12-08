using System;

namespace Lorekeeper.Core.Rag
{
    /// <summary>A lore source file, usually Markdown.</summary>
    public sealed class LoreDocument
    {
        public LoreDocument(string id, string markdown)
        {
            Id = string.IsNullOrEmpty(id) ? throw new ArgumentException("Document id is required.", nameof(id)) : id;
            Markdown = markdown ?? throw new ArgumentNullException(nameof(markdown));
        }

        public string Id { get; }

        public string Markdown { get; }
    }

    /// <summary>A retrievable piece of a document. <see cref="Text"/> is exactly what gets injected into the prompt.</summary>
    public sealed class Chunk
    {
        public Chunk(string id, string documentId, string heading, string text, int tokenEstimate)
        {
            Id = string.IsNullOrEmpty(id) ? throw new ArgumentException("Chunk id is required.", nameof(id)) : id;
            DocumentId = documentId ?? throw new ArgumentNullException(nameof(documentId));
            Heading = heading ?? throw new ArgumentNullException(nameof(heading));
            Text = text ?? throw new ArgumentNullException(nameof(text));
            TokenEstimate = tokenEstimate;
        }

        public string Id { get; }

        public string DocumentId { get; }

        public string Heading { get; }

        public string Text { get; }

        public int TokenEstimate { get; }
    }

    public sealed class SearchHit
    {
        public SearchHit(Chunk chunk, double score)
        {
            Chunk = chunk ?? throw new ArgumentNullException(nameof(chunk));
            Score = score;
        }

        public Chunk Chunk { get; }

        public double Score { get; }
    }
}
