namespace ImmunoCare.Domain.Medical;

/// <summary>Who pays for a medical request (Step 2, "Coverage &amp; Entitlement").</summary>
public enum CoverageType
{
    /// <summary>100% by the employer.</summary>
    CompanyCovered,

    /// <summary>Company and crew share the cost; the company's share is a percentage (1–99).</summary>
    PartiallyCovered,

    /// <summary>The crew member pays; not company covered.</summary>
    SelfPay,
}
