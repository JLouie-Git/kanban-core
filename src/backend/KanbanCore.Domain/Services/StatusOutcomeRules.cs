using KanbanCore.Domain.Enums;

namespace KanbanCore.Domain.Services;

public static class StatusOutcomeRules
{
    // Also used in EF queries so terminal classification has one source of truth.
    public static IReadOnlyCollection<StatusOutcome> TerminalOutcomes { get; } =
        Array.AsReadOnly(new[] { StatusOutcome.Completed, StatusOutcome.Cancelled, StatusOutcome.Rejected });

    public static bool IsTerminal(this StatusOutcome outcome) => TerminalOutcomes.Contains(outcome);

    public static void Validate(StatusOutcome outcome)
    {
        if (!Enum.IsDefined(outcome))
            throw new ArgumentException("Status outcome is invalid.", nameof(outcome));
    }
}
