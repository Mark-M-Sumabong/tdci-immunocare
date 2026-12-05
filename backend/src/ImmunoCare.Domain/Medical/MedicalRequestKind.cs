namespace ImmunoCare.Domain.Medical;

/// <summary>
/// What kind of request it is (the wizard's "Request Type" cards). Not to be confused with
/// <see cref="MedicalRequestType"/>, the reporting category that follows from the request's purpose.
/// </summary>
public enum MedicalRequestKind
{
    /// <summary>A new medical service: an exam, clearance, vaccination or test.</summary>
    MedicalService,

    /// <summary>Follow-up or re-evaluation of an earlier request.</summary>
    FollowUp,

    /// <summary>An additional test or requirement on top of an earlier request.</summary>
    AdditionalTest,

    /// <summary>Anything else; described in <see cref="MedicalRequest.RequestTypeOtherText"/>.</summary>
    Other,
}
