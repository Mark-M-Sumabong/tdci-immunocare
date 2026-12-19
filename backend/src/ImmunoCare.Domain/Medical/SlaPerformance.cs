using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

// The company figures behind the SLA & Performance tab (medical-request-sla-tab.md, S5, S12): one outcome row per
// ended request and one duration row per completed request and step, written when the request ends; the tab's
// aggregates are read from them. Durations are working days on the client's clock, unrounded.

/// <summary>How a request ended.</summary>
public enum RequestSlaOutcome
{
    Completed,
    Rejected,
    Cancelled,
}

/// <summary>A completed request against its SLA.</summary>
public enum RequestSlaResult
{
    Met,
    Breached,
}

/// <summary>An ended request's SLA outcome: one row per request (S5).</summary>
public sealed class MedicalRequestSlaOutcome : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public int PurposeId { get; set; }

    /// <summary>The request's clinic when it ended; null without one.</summary>
    public int? ClinicId { get; set; }

    public RequestSlaOutcome Outcome { get; set; }

    public DateTimeOffset EndedAt { get; set; }

    /// <summary>The first day of the month it ended, on the client's clock.</summary>
    public DateOnly EndedMonth { get; set; }

    /// <summary>Met or Breached, for Completed requests whose SLA started; null otherwise.</summary>
    public RequestSlaResult? SlaResult { get; set; }

    public int TargetWorkingDays { get; set; }

    /// <summary>The SLA's Time Elapsed (approval to results recorded), Completed only.</summary>
    public decimal? SlaDays { get; set; }

    /// <summary>Step 2, submission to approval, when completed.</summary>
    public decimal? ApprovalDays { get; set; }

    /// <summary>Step 5, check-in to results recorded, when completed.</summary>
    public decimal? ClinicDays { get; set; }

    /// <summary>Submission to completion, Completed only.</summary>
    public decimal? OverallDays { get; set; }

    /// <summary>Written by the start-up backfill for a request that ended before this table existed.</summary>
    public bool Backfilled { get; set; }
}

/// <summary>A completed request's step duration: one row per request and step (S5). The medians come from these.</summary>
public sealed class MedicalRequestStepDuration : AuditableEntity, IClientOwned
{
    public const int StepKeyMaxLength = 40;

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public int PurposeId { get; set; }

    public int? ClinicId { get; set; }

    public required string StepKey { get; set; }

    public int StepNumber { get; set; }

    public decimal Days { get; set; }

    /// <summary>The step's target from the request's snapshot.</summary>
    public decimal TargetDays { get; set; }

    /// <summary>Reached by the end of its target date; null when either was unknown.</summary>
    public bool? OnTime { get; set; }

    public DateOnly EndedMonth { get; set; }
}

/// <summary>A client's SLA performance settings (S12): one row per client, flagged for business review.</summary>
public sealed class ClientSlaSettings : AuditableEntity, IClientOwned
{
    public const decimal DefaultRiskSlackDays = 1.0m;
    public const int DefaultMedianMinimumSamples = 10;
    public const int DefaultMinimumSampleSize = 5;

    public int ClientId { get; set; }

    public decimal RiskSlackDays { get; set; } = DefaultRiskSlackDays;

    public int MedianMinimumSamples { get; set; } = DefaultMedianMinimumSamples;

    public int MinimumSampleSize { get; set; } = DefaultMinimumSampleSize;

    public bool NeedsBusinessReview { get; set; } = true;
}
