using System;
using System.Collections.Generic;

namespace Lorekeeper.Core.Llm
{
    /// <summary>
    /// Arguments of a tool call, already parsed from JSON by the provider adapter.
    /// Values are <see cref="string"/>, <see cref="long"/>, <see cref="double"/>, <see cref="bool"/>,
    /// <c>null</c>, or nested lists/dictionaries of those.
    /// The model can send anything, so every getter is a Try-method: tools validate, never trust.
    /// </summary>
    public sealed class ToolArguments
    {
        public static readonly ToolArguments Empty = new ToolArguments(new Dictionary<string, object?>());

        public ToolArguments(IReadOnlyDictionary<string, object?> values)
        {
            Values = values ?? throw new ArgumentNullException(nameof(values));
        }

        public IReadOnlyDictionary<string, object?> Values { get; }

        public bool Has(string name) => Values.ContainsKey(name);

        public bool TryGetString(string name, out string value)
        {
            if (Values.TryGetValue(name, out var raw) && raw is string s)
            {
                value = s;
                return true;
            }

            value = string.Empty;
            return false;
        }

        public bool TryGetInteger(string name, out long value)
        {
            value = 0;
            if (!Values.TryGetValue(name, out var raw))
            {
                return false;
            }

            switch (raw)
            {
                case long l:
                    value = l;
                    return true;
                case int i:
                    value = i;
                    return true;
                case double d when Math.Abs(d - Math.Round(d)) < double.Epsilon && d >= long.MinValue && d <= long.MaxValue:
                    value = (long)d;
                    return true;
                default:
                    return false;
            }
        }

        public bool TryGetBoolean(string name, out bool value)
        {
            if (Values.TryGetValue(name, out var raw) && raw is bool b)
            {
                value = b;
                return true;
            }

            value = false;
            return false;
        }
    }
}
