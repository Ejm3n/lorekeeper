using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Lorekeeper.Core.Rag
{
    /// <summary>
    /// Splits Markdown at headings, then packs paragraphs into chunks of at most <c>maxTokens</c>.
    /// Each chunk starts with its heading path ("Hollowmere &gt; The Drowned Bell") so a chunk
    /// stays self-explanatory after it is cut out of its document.
    /// </summary>
    public sealed class HeadingChunker : IChunker
    {
        private readonly ITokenEstimator _tokens;
        private readonly int _maxTokens;

        public HeadingChunker(ITokenEstimator tokens, int maxTokens)
        {
            _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
            _maxTokens = maxTokens > 0 ? maxTokens : throw new ArgumentOutOfRangeException(nameof(maxTokens));
        }

        public string Name => "heading-" + _maxTokens.ToString(CultureInfo.InvariantCulture);

        public IReadOnlyList<Chunk> Split(LoreDocument document)
        {
            var chunks = new List<Chunk>();
            var title = document.Id;
            var section = string.Empty;
            var paragraphs = new List<string>();
            var paragraph = new StringBuilder();

            void EndParagraph()
            {
                if (paragraph.Length > 0)
                {
                    paragraphs.Add(paragraph.ToString().Trim());
                    paragraph.Clear();
                }
            }

            void EndSection()
            {
                EndParagraph();
                Pack(document.Id, title, section, paragraphs, chunks);
                paragraphs.Clear();
            }

            foreach (var rawLine in document.Markdown.Replace("\r\n", "\n").Split('\n'))
            {
                var line = rawLine.TrimEnd();
                if (line.StartsWith("# ", StringComparison.Ordinal))
                {
                    EndSection();
                    title = line.Substring(2).Trim();
                    section = string.Empty;
                }
                else if (line.StartsWith("## ", StringComparison.Ordinal))
                {
                    EndSection();
                    section = line.Substring(3).Trim();
                }
                else if (line.Length == 0)
                {
                    EndParagraph();
                }
                else
                {
                    paragraph.Append(paragraph.Length > 0 ? " " : string.Empty).Append(line.Trim());
                }
            }

            EndSection();
            return chunks;
        }

        private void Pack(string documentId, string title, string section, List<string> paragraphs, List<Chunk> chunks)
        {
            if (paragraphs.Count == 0)
            {
                return;
            }

            var heading = section.Length == 0 ? title : title + " > " + section;
            var slug = Slug.From(section.Length == 0 ? title : section);
            var body = new StringBuilder();
            var part = 0;

            void Emit()
            {
                if (body.Length == 0)
                {
                    return;
                }

                var text = heading + "\n" + body.ToString().Trim();
                part++;
                var id = documentId + "#" + slug + "-" + part.ToString(CultureInfo.InvariantCulture);
                chunks.Add(new Chunk(id, documentId, heading, text, _tokens.Estimate(text)));
                body.Clear();
            }

            foreach (var p in paragraphs)
            {
                var candidate = body.Length == 0 ? p : body + "\n\n" + p;
                if (body.Length > 0 && _tokens.Estimate(heading + "\n" + candidate) > _maxTokens)
                {
                    Emit();
                }

                body.Append(body.Length > 0 ? "\n\n" : string.Empty).Append(p);
            }

            Emit();
        }
    }

    /// <summary>
    /// Heading-blind sliding window over words, with overlap so a fact cut at a boundary survives
    /// in the next window. The classic baseline the heading-aware chunker is compared against.
    /// </summary>
    public sealed class FixedWindowChunker : IChunker
    {
        private static readonly char[] Whitespace = { ' ', '\n', '\r', '\t' };
        private readonly ITokenEstimator _tokens;
        private readonly int _windowTokens;
        private readonly int _overlapTokens;

        public FixedWindowChunker(ITokenEstimator tokens, int windowTokens, int overlapTokens)
        {
            _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
            if (windowTokens <= 0 || overlapTokens < 0 || overlapTokens >= windowTokens)
            {
                throw new ArgumentOutOfRangeException(nameof(overlapTokens), "Expected 0 <= overlap < window.");
            }

            _windowTokens = windowTokens;
            _overlapTokens = overlapTokens;
        }

        public string Name => string.Format(CultureInfo.InvariantCulture, "window-{0}/{1}", _windowTokens, _overlapTokens);

        public IReadOnlyList<Chunk> Split(LoreDocument document)
        {
            var words = document.Markdown
                .Split(Whitespace, StringSplitOptions.RemoveEmptyEntries)
                .Where(w => w != "#" && w != "##")
                .ToArray();
            var chunks = new List<Chunk>();
            var start = 0;
            var part = 0;
            while (start < words.Length)
            {
                var end = start;
                while (end < words.Length && _tokens.Estimate(Join(words, start, end + 1)) <= _windowTokens)
                {
                    end++;
                }

                end = Math.Max(end, start + 1);
                var text = Join(words, start, end);
                part++;
                var id = document.Id + "#w" + part.ToString(CultureInfo.InvariantCulture);
                chunks.Add(new Chunk(id, document.Id, document.Id, text, _tokens.Estimate(text)));
                if (end >= words.Length)
                {
                    break;
                }

                start = Math.Max(start + 1, end - WordsForTokens(words, end, _overlapTokens));
            }

            return chunks;
        }

        private static string Join(string[] words, int from, int to) => string.Join(" ", words, from, to - from);

        // Number of words, counted backwards from 'end', that fit into 'tokens'.
        private int WordsForTokens(string[] words, int end, int tokens)
        {
            var count = 0;
            while (end - count - 1 >= 0 && _tokens.Estimate(Join(words, end - count - 1, end)) <= tokens)
            {
                count++;
            }

            return count;
        }
    }

    internal static class Slug
    {
        public static string From(string text)
        {
            var builder = new StringBuilder();
            foreach (var ch in text.ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(ch))
                {
                    builder.Append(ch);
                }
                else if (builder.Length > 0 && builder[builder.Length - 1] != '-')
                {
                    builder.Append('-');
                }
            }

            return builder.ToString().Trim('-');
        }
    }
}
