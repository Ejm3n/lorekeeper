using System;
using System.Linq;
using Lorekeeper.Core.Cost;
using Newtonsoft.Json.Linq;

namespace Lorekeeper.Wire.Json
{
    /// <summary>Reads <c>config/pricing.json</c>. Prices are data with a date and a source, not constants in code.</summary>
    public static class PriceTableJson
    {
        public static PriceTable Parse(string json)
        {
            var root = JObject.Parse(json);
            var models = (JArray?)root["models"] ?? throw new FormatException("Missing 'models'.");
            var prices = models.Cast<JObject>().Select(m =>
            {
                var id = m.Value<string>("id") ?? throw new FormatException("Model without 'id'.");
                var standard = Tier((JObject?)m["standard"] ?? throw new FormatException($"'{id}' has no 'standard' tier."));
                var longContext = (JObject?)m["long_context"];
                return longContext == null
                    ? new ModelPrice(id, standard)
                    : new ModelPrice(id, standard, longContext.Value<long>("above_prompt_tokens"), Tier(longContext));
            });

            return new PriceTable(
                prices,
                root.Value<string>("as_of") ?? throw new FormatException("Missing 'as_of'."),
                root.Value<string>("source") ?? string.Empty);
        }

        private static PriceTier Tier(JObject json) => new PriceTier(
            json.Value<decimal>("input"),
            json.Value<decimal>("output"),
            json.Value<decimal>("cache_read"),
            json.Value<decimal>("cache_write"));
    }
}
