using Expert.Domain;
using Expert.Sdk;

namespace Expert.Server;

public sealed class BudgetedHistoryService(HistoryAnswerService history, IQuestionRepository questions,
    AiSettings settings, IAiBudgetLedger ledger, IHumanFallbackQueue humanQueue, IHistoryModelClient modelClient)
{
    public async Task<HistoryAnswerDto> AskAsync(string text, string? locale, CancellationToken ct)
    {
        var result = history.Ask(text);
        if (result.Outcome != AskOutcome.VerifiedHistory)
        {
            var pending = humanQueue.GetOrCreate(result.QuestionId, "no_verified_source", DateTimeOffset.UtcNow);
            return new(result.QuestionId, result.Outcome == AskOutcome.PendingVerification ? "pending_verification" : "pending_human",
                null, null, pending.Id, "no_verified_source");
        }
        var source = questions.Find(result.QuestionId);
        if (source is null || source.State != QuestionState.Verified)
            return Human(result.QuestionId, "source_unavailable");
        var input = new SelectionInput(text, source.Id, source.Text);
        var now = DateTimeOffset.UtcNow;
        var estimates = HistoryModelClient.ConservativeInputTokens(input);
        var configured = settings.Models.Where(m => m.TryEndpoint(out _) &&
            !string.IsNullOrWhiteSpace(m.Model) &&
            (m.Local || (!string.IsNullOrWhiteSpace(m.CredentialEnvironmentVariable) &&
             !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(m.CredentialEnvironmentVariable)))))
            .GroupBy(m => m.Id, StringComparer.Ordinal).Where(g => g.Count() == 1).Select(g => g.Single()).ToArray();
        var language = string.IsNullOrWhiteSpace(locale) ? "fr" : locale.Trim();
        var eligible = AiRoutingPolicy.Eligible(configured.Select(m => m.Policy), language, estimates, now, settings.AllowExternal && settings.MonthlyBudgetEur > 0m, settings.Criteria);
        if (eligible.Count == 0) return Human(source.Id, "no_eligible_model");
        var selected = eligible.FirstOrDefault(m =>
            ledger.TryReserve(now, Math.Max(0m, settings.MonthlyBudgetEur), m.MaximumChargeEur));
        if (selected is null) return Human(source.Id, "insufficient_credit");
        var config = configured.Single(m => m.Id == selected.Id);
        SelectionResult decision;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(settings.MaximumProcessingMilliseconds));
        try
        {
            decision = await modelClient.SelectAsync(config, input, deadline.Token).WaitAsync(deadline.Token);
            if (deadline.IsCancellationRequested) return Human(source.Id, "provider_timeout");
        }
        catch (OperationCanceledException)
        {
            return Human(source.Id, "provider_timeout");
        }
        catch (Exception)
        {
            return Human(source.Id, "provider_unavailable");
        }
        if (decision.Outcome != SelectionOutcome.Selected || decision.SourceId != source.Id)
            return Human(source.Id, decision.Outcome switch
            {
                SelectionOutcome.ProviderQuota => "provider_quota",
                SelectionOutcome.NoMatch => "model_no_match",
                _ => "provider_unavailable"
            });
        var fresh = questions.Find(source.Id);
        if (fresh is null || fresh.State != QuestionState.Verified || fresh.AnswerRevision != source.AnswerRevision)
            return Human(source.Id, "source_unavailable");
        return new(fresh.Id, "verified_history", fresh.VerifiedAnswer, fresh.VerifiedAt, Origin: "ai_from_verified_human", SourceRevision: fresh.AnswerRevision);

        HistoryAnswerDto Human(Guid id, string reason)
        {
            var request = humanQueue.GetOrCreate(id, reason, DateTimeOffset.UtcNow);
            return new(id, "pending_human", null, null, request.Id, reason);
        }
    }
}
