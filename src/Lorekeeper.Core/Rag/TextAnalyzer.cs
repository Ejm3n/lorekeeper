using System;
using System.Collections.Generic;
using System.Text;

namespace Lorekeeper.Core.Rag
{
    /// <summary>
    /// Turns text into index terms: lower-case, split on anything that is not a letter or digit,
    /// drop stop words, and fold simple English plurals ("lanterns" -> "lantern").
    /// The same analyzer must run at index and query time, otherwise terms never match.
    /// </summary>
    public static class TextAnalyzer
    {
        private static readonly HashSet<string> StopWords = new HashSet<string>(StringComparer.Ordinal)
        {
            "a", "an", "and", "are", "as", "at", "be", "but", "by", "can", "did", "do", "does", "for", "from",
            "had", "has", "have", "he", "her", "his", "how", "i", "if", "in", "into", "is", "it", "its", "me",
            "my", "of", "on", "or", "our", "she", "so", "than", "that", "the", "their", "them", "then", "there",
            "these", "they", "this", "to", "was", "we", "were", "what", "when", "where", "which", "who", "why",
            "will", "with", "would", "you", "your",
        };

        public static IReadOnlyList<string> Tokenize(string text)
        {
            var terms = new List<string>();
            if (string.IsNullOrEmpty(text))
            {
                return terms;
            }

            var current = new StringBuilder();
            foreach (var ch in text)
            {
                if (char.IsLetterOrDigit(ch))
                {
                    current.Append(char.ToLowerInvariant(ch));
                }
                else
                {
                    Flush(current, terms);
                }
            }

            Flush(current, terms);
            return terms;
        }

        internal static string Stem(string token)
        {
            if (token.Length <= 3)
            {
                return token;
            }

            if (token.EndsWith("ies", StringComparison.Ordinal) && token.Length > 4)
            {
                return string.Concat(token.AsSpan(0, token.Length - 3), "y");
            }

            if (token.EndsWith("ches", StringComparison.Ordinal)
                || token.EndsWith("shes", StringComparison.Ordinal)
                || token.EndsWith("xes", StringComparison.Ordinal)
                || token.EndsWith("sses", StringComparison.Ordinal))
            {
                return token.Substring(0, token.Length - 2);
            }

            if (token[token.Length - 1] == 's'
                && !token.EndsWith("ss", StringComparison.Ordinal)
                && !token.EndsWith("us", StringComparison.Ordinal)
                && !token.EndsWith("is", StringComparison.Ordinal))
            {
                return token.Substring(0, token.Length - 1);
            }

            return token;
        }

        private static void Flush(StringBuilder current, List<string> terms)
        {
            if (current.Length == 0)
            {
                return;
            }

            var token = current.ToString();
            current.Clear();
            if (token.Length < 2 || StopWords.Contains(token))
            {
                return;
            }

            terms.Add(Stem(token));
        }
    }
}
