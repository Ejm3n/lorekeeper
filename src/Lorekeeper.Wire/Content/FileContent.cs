using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Lorekeeper.Core.Cost;
using Lorekeeper.Core.Rag;
using Lorekeeper.Wire.Json;

namespace Lorekeeper.Wire.Content
{
    /// <summary>
    /// Loads game content from the repository for .NET hosts (gateway, evals, MCP server).
    /// Unity loads the same files as TextAssets instead; both end up in the same Core types.
    /// </summary>
    public sealed class FileContent
    {
        private const string Marker = "Lorekeeper.sln";

        public FileContent(string repoRoot)
        {
            RepoRoot = Directory.Exists(repoRoot) ? repoRoot : throw new DirectoryNotFoundException(repoRoot);
        }

        public string RepoRoot { get; }

        public string LoreDirectory => Path.Combine(RepoRoot, "content", "lore");

        public string WorldFile => Path.Combine(RepoRoot, "content", "world", "world.json");

        public string PricingFile => Path.Combine(RepoRoot, "config", "pricing.json");

        /// <summary>Walks up from <paramref name="start"/> (default: current directory) to the folder with the solution file.</summary>
        public static FileContent Discover(string? start = null)
        {
            var fromEnvironment = Environment.GetEnvironmentVariable("LOREKEEPER_ROOT");
            if (!string.IsNullOrEmpty(fromEnvironment))
            {
                return new FileContent(fromEnvironment);
            }

            var directory = new DirectoryInfo(start ?? Directory.GetCurrentDirectory());
            while (directory != null && !File.Exists(Path.Combine(directory.FullName, Marker)))
            {
                directory = directory.Parent;
            }

            return directory != null
                ? new FileContent(directory.FullName)
                : throw new DirectoryNotFoundException($"No {Marker} above '{start ?? Directory.GetCurrentDirectory()}'. Set LOREKEEPER_ROOT.");
        }

        /// <summary>Sorted by file name so chunk order, and everything built from it, is deterministic.</summary>
        public IReadOnlyList<LoreDocument> LoadLore() =>
            Directory.GetFiles(LoreDirectory, "*.md")
                .OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => new LoreDocument(Path.GetFileNameWithoutExtension(p), File.ReadAllText(p)))
                .ToList();

        public WorldDefinition LoadWorld() => WorldJson.Parse(File.ReadAllText(WorldFile));

        public PriceTable LoadPrices() => PriceTableJson.Parse(File.ReadAllText(PricingFile));

        public string PathOf(params string[] parts) => Path.Combine(new[] { RepoRoot }.Concat(parts).ToArray());
    }
}
