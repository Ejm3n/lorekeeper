using System;
using System.Collections.Generic;
using System.Linq;
using Lorekeeper.Core.Llm;
using Newtonsoft.Json.Linq;

namespace Lorekeeper.Wire.Json
{
    /// <summary>Converts tool arguments between JSON and the plain CLR values <see cref="ToolArguments"/> holds.</summary>
    public static class ToolArgumentsJson
    {
        public static JObject ToJson(ToolArguments arguments)
        {
            if (arguments == null)
            {
                throw new ArgumentNullException(nameof(arguments));
            }

            var json = new JObject();
            foreach (var pair in arguments.Values.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                json[pair.Key] = ToToken(pair.Value);
            }

            return json;
        }

        public static ToolArguments FromJson(JObject json)
        {
            if (json == null)
            {
                throw new ArgumentNullException(nameof(json));
            }

            return new ToolArguments(json.Properties().ToDictionary(p => p.Name, p => FromToken(p.Value), StringComparer.Ordinal));
        }

        public static ToolArguments Parse(string json) =>
            string.IsNullOrWhiteSpace(json) ? ToolArguments.Empty : FromJson(JObject.Parse(json));

        private static JToken ToToken(object? value)
        {
            switch (value)
            {
                case null:
                    return JValue.CreateNull();
                case IReadOnlyDictionary<string, object?> map:
                    var obj = new JObject();
                    foreach (var pair in map.OrderBy(p => p.Key, StringComparer.Ordinal))
                    {
                        obj[pair.Key] = ToToken(pair.Value);
                    }

                    return obj;
                case IReadOnlyList<object?> list:
                    return new JArray(list.Select(ToToken));
                default:
                    return new JValue(value);
            }
        }

        private static object? FromToken(JToken token)
        {
            switch (token.Type)
            {
                case JTokenType.Null:
                case JTokenType.Undefined:
                    return null;
                case JTokenType.String:
                    return token.Value<string>();
                case JTokenType.Integer:
                    return token.Value<long>();
                case JTokenType.Float:
                    return token.Value<double>();
                case JTokenType.Boolean:
                    return token.Value<bool>();
                case JTokenType.Object:
                    return ((JObject)token).Properties().ToDictionary(p => p.Name, p => FromToken(p.Value), StringComparer.Ordinal);
                case JTokenType.Array:
                    return ((JArray)token).Select(FromToken).ToList();
                default:
                    return token.ToString();
            }
        }
    }
}
