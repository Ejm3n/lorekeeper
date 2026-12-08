using System;
using System.Collections.Generic;
using System.Linq;

namespace Lorekeeper.Core.Cost
{
    /// <summary>
    /// Known model prices. Lookup accepts dated snapshots: <c>gpt-6.2-sol-2026-09-01</c> resolves to
    /// the <c>gpt-6.2-sol</c> entry, because APIs often echo a snapshot id instead of the alias.
    /// </summary>
    public sealed class PriceTable
    {
        private readonly Dictionary<string, ModelPrice> _byId;

        public PriceTable(IEnumerable<ModelPrice> prices, string asOf, string source)
        {
            if (prices == null)
            {
                throw new ArgumentNullException(nameof(prices));
            }

            _byId = new Dictionary<string, ModelPrice>(StringComparer.OrdinalIgnoreCase);
            foreach (var price in prices)
            {
                if (_byId.ContainsKey(price.ModelId))
                {
                    throw new ArgumentException($"Duplicate price for '{price.ModelId}'.", nameof(prices));
                }

                _byId.Add(price.ModelId, price);
            }

            AsOf = asOf ?? throw new ArgumentNullException(nameof(asOf));
            Source = source ?? throw new ArgumentNullException(nameof(source));
        }

        /// <summary>Date the prices were checked (ISO-8601). Prices drift; reports print this.</summary>
        public string AsOf { get; }

        public string Source { get; }

        public IReadOnlyCollection<ModelPrice> Models => _byId.Values;

        public bool TryGet(string modelId, out ModelPrice price)
        {
            if (_byId.TryGetValue(modelId, out price!))
            {
                return true;
            }

            // Longest known id that is a prefix followed by '-' (snapshot suffix).
            var match = _byId.Keys
                .Where(id => modelId.Length > id.Length
                             && modelId.StartsWith(id, StringComparison.OrdinalIgnoreCase)
                             && modelId[id.Length] == '-')
                .OrderByDescending(id => id.Length)
                .FirstOrDefault();
            if (match != null)
            {
                price = _byId[match];
                return true;
            }

            price = null!;
            return false;
        }

        public ModelPrice Get(string modelId) =>
            TryGet(modelId, out var price)
                ? price
                : throw new KeyNotFoundException($"No price for model '{modelId}'. Add it to config/pricing.json: unpriced calls are not allowed.");
    }
}
