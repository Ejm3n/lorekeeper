using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lorekeeper.Core.Llm;

namespace Lorekeeper.Core.Tools
{
    public sealed class ToolOutcome
    {
        private ToolOutcome(string content, bool isError)
        {
            Content = content;
            IsError = isError;
        }

        public string Content { get; }

        /// <summary>Sent back as an error tool result, so the model can correct itself in the next round.</summary>
        public bool IsError { get; }

        public static ToolOutcome Ok(string content) => new ToolOutcome(content, false);

        public static ToolOutcome Error(string content) => new ToolOutcome(content, true);
    }

    /// <summary>A game action the model may request.</summary>
    public interface IGameTool
    {
        ToolSpec Spec { get; }

        /// <summary>Called only with arguments that already passed schema validation.</summary>
        ToolOutcome Execute(ToolArguments arguments);
    }

    /// <summary>
    /// Owns the tool set of one NPC: publishes the specs and is the single place tool calls execute.
    /// Model output is untrusted input, so every call is validated against its own spec first.
    /// </summary>
    public sealed class ToolRegistry
    {
        private readonly Dictionary<string, IGameTool> _tools;

        public ToolRegistry(IEnumerable<IGameTool> tools)
        {
            _tools = new Dictionary<string, IGameTool>(StringComparer.Ordinal);
            foreach (var tool in tools)
            {
                if (_tools.ContainsKey(tool.Spec.Name))
                {
                    throw new ArgumentException($"Duplicate tool '{tool.Spec.Name}'.", nameof(tools));
                }

                _tools.Add(tool.Spec.Name, tool);
            }

            Specs = _tools.Values.Select(t => t.Spec).OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
        }

        /// <summary>Sorted by name: tool definitions open the prompt and must not reorder between calls.</summary>
        public IReadOnlyList<ToolSpec> Specs { get; }

        public ToolOutcome Execute(ToolCallBlock call)
        {
            if (call == null)
            {
                throw new ArgumentNullException(nameof(call));
            }

            if (!_tools.TryGetValue(call.Name, out var tool))
            {
                return ToolOutcome.Error($"Unknown tool '{call.Name}'. Available: {string.Join(", ", _tools.Keys.OrderBy(k => k, StringComparer.Ordinal))}.");
            }

            var problem = Validate(tool.Spec, call.Arguments);
            return problem == null ? tool.Execute(call.Arguments) : ToolOutcome.Error(problem);
        }

        internal static string? Validate(ToolSpec spec, ToolArguments arguments)
        {
            var known = new HashSet<string>(spec.Parameters.Select(p => p.Name), StringComparer.Ordinal);
            var unknown = arguments.Values.Keys.Where(k => !known.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
            if (unknown.Count > 0)
            {
                return $"Unknown argument(s): {string.Join(", ", unknown)}.";
            }

            foreach (var parameter in spec.Parameters)
            {
                if (!arguments.Has(parameter.Name) || arguments.Values[parameter.Name] == null)
                {
                    if (parameter.Required)
                    {
                        return $"Missing required argument '{parameter.Name}'.";
                    }

                    continue;
                }

                switch (parameter.Type)
                {
                    case ParameterType.String:
                        if (!arguments.TryGetString(parameter.Name, out var text))
                        {
                            return $"Argument '{parameter.Name}' must be a string.";
                        }

                        if (parameter.AllowedValues.Count > 0 && !parameter.AllowedValues.Contains(text, StringComparer.Ordinal))
                        {
                            return string.Format(
                                CultureInfo.InvariantCulture,
                                "Argument '{0}' must be one of: {1}.",
                                parameter.Name,
                                string.Join(", ", parameter.AllowedValues));
                        }

                        break;
                    case ParameterType.Integer:
                        if (!arguments.TryGetInteger(parameter.Name, out _))
                        {
                            return $"Argument '{parameter.Name}' must be an integer.";
                        }

                        break;
                    case ParameterType.Boolean:
                        if (!arguments.TryGetBoolean(parameter.Name, out _))
                        {
                            return $"Argument '{parameter.Name}' must be true or false.";
                        }

                        break;
                    default:
                        throw new InvalidOperationException($"Unsupported parameter type {parameter.Type}.");
                }
            }

            return null;
        }
    }
}
