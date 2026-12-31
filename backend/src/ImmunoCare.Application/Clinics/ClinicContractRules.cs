using System.Globalization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;

namespace ImmunoCare.Application.Clinics;

/// <summary>Contracts of one clinic follow each other and never overlap (docs/architecture/clinic-management.md, section 3.5).</summary>
public static class ClinicContractRules
{
    public const int MaxYears = 20;

    public const string EnterReference = "Enter the contract's reference.";
    public const string ReferenceUsed = "This clinic already has a contract with this reference.";
    public const string EndsBeforeStart = "This can't be before the first day.";
    public const string EnterReason = "Enter a reason.";
    public const string EndTooEarly = "Choose today or a later date.";

    public static readonly string TooLong = $"A contract can run at most {MaxYears} years.";

    public static string EndTooLate(DateOnly lastDay) => $"Choose a date before {Text(lastDay)}, the contract's last day.";

    public static void CheckNew(ClinicContract contract, IReadOnlyCollection<ClinicContract> existing, FieldErrors errors)
    {
        if (string.IsNullOrWhiteSpace(contract.Reference))
        {
            errors.Add(ClinicFields.Reference, EnterReference);
        }
        else if (contract.Reference.Length > ClinicContract.ReferenceMaxLength)
        {
            errors.Add(ClinicFields.Reference, $"Enter at most {ClinicContract.ReferenceMaxLength} characters.");
        }
        else if (existing.Any(c => string.Equals(c.Reference, contract.Reference, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add(ClinicFields.Reference, ReferenceUsed);
        }

        if (contract.Notes?.Length > ClinicContract.NotesMaxLength)
        {
            errors.Add(ClinicFields.Notes, $"Enter at most {ClinicContract.NotesMaxLength} characters.");
        }

        if (contract.EndsOn < contract.StartsOn)
        {
            errors.Add(ClinicFields.EndsOn, EndsBeforeStart);
        }
        else if (contract.EndsOn >= contract.StartsOn.AddYears(MaxYears))
        {
            errors.Add(ClinicFields.EndsOn, TooLong);
        }
    }

    /// <summary>The contract the new one would overlap; null when there is none. One called off before it began never counts.</summary>
    public static ClinicContract? Overlapping(ClinicContract contract, IEnumerable<ClinicContract> existing) =>
        existing.Where(c => !c.NeverBegan && c.StartsOn <= contract.LastDay && contract.StartsOn <= c.LastDay).MinBy(c => c.StartsOn);

    /// <summary>
    /// Whether it can still be ended early: not when it is over, ended already, or in its last day.
    /// </summary>
    public static bool CanEnd(ClinicContract contract, DateOnly today) => contract.EndedOn is null && today < contract.EndsOn;

    /// <summary>
    /// Ends it early, with <paramref name="lastDay"/> as its last day. A contract that hasn't begun is called off as a
    /// whole, whatever the day. The caller has checked <see cref="CanEnd"/>.
    /// </summary>
    public static void End(ClinicContract contract, DateOnly lastDay, string? reason, DateOnly today, FieldErrors errors)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            errors.Add(ClinicFields.Reason, EnterReason);
        }
        else if (reason.Trim().Length > ClinicContract.EndReasonMaxLength)
        {
            errors.Add(ClinicFields.Reason, $"Enter at most {ClinicContract.EndReasonMaxLength} characters.");
        }

        var begun = contract.StartsOn <= today;
        if (begun && lastDay < today)
        {
            errors.Add(ClinicFields.EndedOn, EndTooEarly);
        }
        else if (begun && lastDay >= contract.EndsOn)
        {
            errors.Add(ClinicFields.EndedOn, EndTooLate(contract.EndsOn));
        }

        if (errors.IsEmpty)
        {
            contract.EndedOn = begun ? lastDay : contract.StartsOn.AddDays(-1);
            contract.EndReason = reason!.Trim();
        }
    }

    private static string Text(DateOnly date) => date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
}
