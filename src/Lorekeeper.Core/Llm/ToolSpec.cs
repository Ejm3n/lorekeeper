using System;
using System.Collections.Generic;

namespace Lorekeeper.Core.Llm
{
    public enum ParameterType
    {
        String,
        Integer,
        Boolean,
    }

    /// <summary>One parameter of a tool. Adapters render it as JSON Schema for the vendor API.</summary>
    public sealed class ToolParameter
    {
        public ToolParameter(string name, ParameterType type, string description, bool required = true, IReadOnlyList<string>? allowedValues = null)
        {
            Name = string.IsNullOrEmpty(name) ? throw new ArgumentException("Parameter name is required.", nameof(name)) : name;
            Type = type;
            Description = description ?? throw new ArgumentNullException(nameof(description));
            Required = required;
            AllowedValues = allowedValues ?? Array.Empty<string>();
            if (AllowedValues.Count > 0 && type != ParameterType.String)
            {
                throw new ArgumentException("Allowed values are only supported for string parameters.", nameof(allowedValues));
            }
        }

        public string Name { get; }

        public ParameterType Type { get; }

        public string Description { get; }

        public bool Required { get; }

        /// <summary>Closed set of values (JSON Schema <c>enum</c>). Empty means any value.</summary>
        public IReadOnlyList<string> AllowedValues { get; }
    }

    /// <summary>
    /// Tool definition sent to the model. Tool definitions are the first thing in the rendered prompt,
    /// so they must be deterministic: any change invalidates the whole prompt cache.
    /// </summary>
    public sealed class ToolSpec
    {
        public ToolSpec(string name, string description, IReadOnlyList<ToolParameter> parameters)
        {
            Name = string.IsNullOrEmpty(name) ? throw new ArgumentException("Tool name is required.", nameof(name)) : name;
            Description = description ?? throw new ArgumentNullException(nameof(description));
            Parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));
        }

        public string Name { get; }

        public string Description { get; }

        public IReadOnlyList<ToolParameter> Parameters { get; }
    }
}
