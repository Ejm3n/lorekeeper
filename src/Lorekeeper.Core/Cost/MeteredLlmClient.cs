using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Lorekeeper.Core.Llm;

namespace Lorekeeper.Core.Cost
{
    /// <summary>
    /// Decorator: prices every call, records it in a <see cref="CostLedger"/> and stops
    /// further calls once the scope's budget is spent. Spend control is one concern, so it lives in one place.
    /// </summary>
    public sealed class MeteredLlmClient : ILlmClient
    {
        private readonly ILlmClient _inner;
        private readonly PriceTable _prices;
        private readonly CostLedger _ledger;
        private readonly decimal? _budgetUsd;

        public MeteredLlmClient(ILlmClient inner, PriceTable prices, CostLedger ledger, decimal? budgetUsd = null)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _prices = prices ?? throw new ArgumentNullException(nameof(prices));
            _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
            if (budgetUsd.HasValue && budgetUsd.Value <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(budgetUsd), "Budget must be positive.");
            }

            _budgetUsd = budgetUsd;
        }

        public async Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            if (_budgetUsd.HasValue && _ledger.TotalUsd >= _budgetUsd.Value)
            {
                throw new BudgetExceededException(string.Format(
                    CultureInfo.InvariantCulture,
                    "Budget of ${0:0.####} is spent (${1:0.####}).",
                    _budgetUsd.Value,
                    _ledger.TotalUsd));
            }

            var response = await _inner.CompleteAsync(request, cancellationToken);
            var cost = CostCalculator.Calculate(response.Usage, _prices.Get(response.Model));
            _ledger.Record(new LedgerEntry(response.Model, response.Usage, cost, response.Latency));
            return response;
        }
    }
}
