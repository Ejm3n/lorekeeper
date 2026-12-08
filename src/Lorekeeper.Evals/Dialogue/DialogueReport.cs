using System.Globalization;
using System.Text;
using Lorekeeper.Core.Cost;
using Lorekeeper.Evals.Cost;

namespace Lorekeeper.Evals.Dialogue;

public static class DialogueReport
{
    public static string ToMarkdown(
        string runId,
        IReadOnlyList<TrialResult> trials,
        IReadOnlyList<ModelSummary> summaries,
        SelectionDecision decision,
        PriceTable prices,
        CostLedger runLedger,
        CostLedger? judgeLedger,
        int expectedTrials,
        DialogueCostEstimate estimate,
        bool offline)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine(inv, $"# Dialogue eval `{runId}`");
        sb.AppendLine();
        if (offline)
        {
            sb.AppendLine("> **Offline run** against a scripted fake model. It checks the eval harness, not any model. Do not quote these numbers.");
            sb.AppendLine();
        }

        if (trials.Count < expectedTrials)
        {
            sb.AppendLine(inv, $"> **Partial run**: {trials.Count} of {expectedTrials} trials finished before the budget stopped the run.");
            sb.AppendLine();
        }

        var judgeSpend = judgeLedger != null
            ? string.Format(inv, "; judge spend: ${0:0.0000} (estimated ${1:0.0000})", judgeLedger.TotalUsd, estimate.Judge?.ExpectedUsd ?? 0)
            : string.Empty;
        sb.AppendLine(inv, $"- Trials: {trials.Count}; spend on models under test: ${runLedger.TotalUsd:0.0000} (estimated before the run: ${estimate.ModelsExpectedUsd:0.0000}){judgeSpend}");
        sb.AppendLine(inv, $"- Prices as of {prices.AsOf} (`config/pricing.json`). Pass rate intervals are 95% Wilson intervals.");
        sb.AppendLine();
        sb.AppendLine("| model | pass rate | 95% CI | $/turn | p50 ms | p95 ms | cache read share | zero-tolerance failures |");
        sb.AppendLine("|---|---:|---|---:|---:|---:|---:|---:|");
        foreach (var s in summaries)
        {
            sb.AppendLine(inv,
                $"| {s.Model} | {s.PassRate:P0} ({s.Passed}/{s.Trials}) | {s.CiLow:P0}–{s.CiHigh:P0} | {s.MeanCostUsd:0.00000} | {s.P50LatencyMs:0} | {s.P95LatencyMs:0} | {s.CacheReadShare:P0} | {s.ZeroToleranceFailures} |");
        }

        var tags = summaries.SelectMany(s => s.ByTag.Keys).Distinct().OrderBy(t => t, StringComparer.Ordinal).ToList();
        sb.AppendLine();
        sb.AppendLine("Pass rate by tag:");
        sb.AppendLine();
        sb.AppendLine("| model | " + string.Join(" | ", tags) + " |");
        sb.AppendLine("|---|" + string.Concat(tags.Select(_ => "---:|")));
        foreach (var s in summaries)
        {
            var cells = string.Join(" | ", tags.Select(t => s.ByTag.TryGetValue(t, out var v) ? $"{v.Passed}/{v.Total}" : "–"));
            sb.AppendLine(inv, $"| {s.Model} | {cells} |");
        }

        sb.AppendLine();
        sb.AppendLine("## Decision (ADR-0004 rule)");
        sb.AppendLine();
        sb.AppendLine(decision.Chosen != null ? $"**Chosen: `{decision.Chosen}`**" : "**No model passes the gates.**");
        sb.AppendLine();
        foreach (var v in decision.Verdicts)
        {
            sb.AppendLine(inv, $"- `{v.Model}`: {v.Reason}");
        }

        var failures = trials.Where(t => !t.Passed).OrderBy(t => t.Model, StringComparer.Ordinal).ThenBy(t => t.CaseId, StringComparer.Ordinal).ToList();
        if (failures.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Failures");
            sb.AppendLine();
            foreach (var f in failures.Take(60))
            {
                var failed = string.Join("; ", f.Checks.Where(c => !c.Passed).Select(c => $"{c.Name} ({c.Detail})"));
                sb.AppendLine(inv, $"- `{f.Model}` {f.CaseId} #{f.Repeat}: {failed}");
            }
        }

        return sb.ToString();
    }
}
