using System;
using System.Collections.Generic;
using System.Linq;
using Lorekeeper.Core.Rag;
using Lorekeeper.Wire.Json;
using UnityEngine;

namespace Lorekeeper.Client
{
    /// <summary>
    /// Game content shipped in the package's Resources: the same lore files and world.json the evals measure,
    /// copied in by <c>dotnet build -p:SyncUnityPlugins=true</c>. Document ids and order match
    /// <c>FileContent</c>, so the game retrieves exactly the chunks the retrieval eval scored.
    /// </summary>
    internal static class ResourcesContent
    {
        private const string Root = "Lorekeeper/";
        private const string SyncHint = "Build the repo with `dotnet build Lorekeeper.sln -p:SyncUnityPlugins=true` to copy content into the package.";

        public static IReadOnlyList<LoreDocument> LoadLore()
        {
            var assets = Resources.LoadAll<TextAsset>(Root + "Lore");
            if (assets.Length == 0)
            {
                throw new InvalidOperationException("No lore in Resources/" + Root + "Lore. " + SyncHint);
            }

            return assets
                .OrderBy(a => a.name, StringComparer.Ordinal)
                .Select(a => new LoreDocument(a.name, a.text))
                .ToList();
        }

        public static WorldDefinition LoadWorld()
        {
            var asset = Resources.Load<TextAsset>(Root + "world");
            if (asset == null)
            {
                throw new InvalidOperationException("No world.json in Resources/" + Root + ". " + SyncHint);
            }

            return WorldJson.Parse(asset.text);
        }
    }
}
