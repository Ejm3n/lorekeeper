using System;
using System.Collections.Generic;
using Lorekeeper.Core.Llm;

namespace Lorekeeper.Core.Cost
{
    public sealed class LedgerEntry
    {
        public LedgerEntry(string model, TokenUsage usage, decimal costUsd, TimeSpan latency)
        {
            Model = model;
            Usage = usage;
            CostUsd = costUsd;
            Latency = latency;
        }

        public string Model { get; }

        public TokenUsage Usage { get; }

        public decimal CostUsd { get; }

        public TimeSpan Latency { get; }
    }

    /// <summary>Thread-safe running total of model calls for one scope (a play session, an eval run).</summary>
    public sealed class CostLedger
    {
        private readonly object _gate = new object();
        private readonly List<LedgerEntry> _entries = new List<LedgerEntry>();
        private decimal _totalUsd;
        private TokenUsage _totalUsage = TokenUsage.Zero;

        public decimal TotalUsd
        {
            get
            {
                lock (_gate)
                {
                    return _totalUsd;
                }
            }
        }

        public TokenUsage TotalUsage
        {
            get
            {
                lock (_gate)
                {
                    return _totalUsage;
                }
            }
        }

        public int Calls
        {
            get
            {
                lock (_gate)
                {
                    return _entries.Count;
                }
            }
        }

        public void Record(LedgerEntry entry)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }

            lock (_gate)
            {
                _entries.Add(entry);
                _totalUsd += entry.CostUsd;
                _totalUsage += entry.Usage;
            }
        }

        public IReadOnlyList<LedgerEntry> Snapshot()
        {
            lock (_gate)
            {
                return _entries.ToArray();
            }
        }
    }
}
