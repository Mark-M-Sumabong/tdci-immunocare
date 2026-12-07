using System.Text.Json.Serialization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>PUT .../drafts/{id}/review as the browser sends it (section 13.10).</summary>
/// <param name="Version">The request's concurrency token, as for Steps 1–3.</param>
/// <param name="Mode"><c>draft</c> (Save as Draft) or <c>advance</c> (Next: the readiness check must pass).</param>
/// <param name="Remarks">The same remarks as Step 1's; at most 500 characters.</param>
public sealed record ReviewInput(uint? Version, string? Mode, string? Remarks);

/// <summary>The 200 answer of PUT .../drafts/{id}/review: the saved draft and its readiness now.</summary>
public sealed record ReviewSaved(
    int Id,
    string RequestNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    uint Version,
    ReadinessResult Readiness)
{
    public static ReviewSaved Of(DraftSaved saved, ReadinessResult readiness) =>
        new(saved.Id, saved.RequestNumber, saved.Status, saved.Version, readiness);
}

/// <summary>The answer to a review save: the usual result, and the readiness (also with a 400 in advance mode).</summary>
public sealed record ReviewSaveResult(DraftSaveResult Result, ReadinessResult? Readiness);

/// <summary>Step 4's part of GET .../drafts/{id}: the attachments, the required documents, and whether the draft is ready.</summary>
public sealed record ReviewAttachView(IReadOnlyList<AttachmentView> Attachments, RequiredDocumentsView RequiredDocuments, bool ReviewAttachComplete)
{
    public static readonly ReviewAttachView Empty = new([], RequiredDocumentsView.None, false);
}

/// <summary>Saves Step 4's remarks (PUT .../drafts/{id}/review). Implemented by <see cref="ReviewDraftService"/>.</summary>
public interface IReviewDrafts
{
    Task<ReviewSaveResult> UpdateAsync(int draftId, ReviewInput input, CancellationToken cancellationToken);

    /// <summary>Step 4's part of the draft view; null when the draft isn't visible.</summary>
    Task<ReviewAttachView?> GetAsync(int draftId, CancellationToken cancellationToken);
}

/// <summary>
/// Checks the remarks; in advance mode also the readiness, judged with the remarks about to be saved, and saves
/// nothing when it fails (so Next never leaves a half-done change).
/// </summary>
public sealed class ReviewDraftService(IAttachmentStore store, ISubmissionReadiness readiness) : IReviewDrafts
{
    public const string ReadinessFailed = "The request isn't ready for submission yet.";

    public async Task<ReviewAttachView?> GetAsync(int draftId, CancellationToken cancellationToken)
    {
        var draft = await store.GetDraftAsync(draftId, cancellationToken);
        if (draft is null)
        {
            return null;
        }

        var attachments = (await store.ListAsync(draftId, cancellationToken)).Select(a => a.View).ToList();
        var required = await AttachmentService.RequiredDocumentsAsync(store, draft, cancellationToken);
        var ready = await readiness.CheckAsync(draftId, cancellationToken);
        return new ReviewAttachView(attachments, required, ready?.Ready == true);
    }

    public async Task<ReviewSaveResult> UpdateAsync(int draftId, ReviewInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var advance = input.Mode switch
        {
            "draft" => false,
            "advance" => true,
            _ => (bool?)null,
        };
        if (advance is null)
        {
            errors.Add(AttachmentFields.Mode, ClinicScheduleValidator.ChooseMode);
        }

        if (input.Version is null)
        {
            errors.Add(AttachmentFields.Version, MedicalRequestDraftValidator.VersionRequired);
        }

        var remarks = string.IsNullOrWhiteSpace(input.Remarks) ? null : input.Remarks.Trim();
        if (remarks?.Length > MedicalRequest.RemarksMaxLength)
        {
            errors.Add(AttachmentFields.Remarks, MedicalRequestDraftValidator.TooLong(MedicalRequest.RemarksMaxLength));
        }

        if (!errors.IsEmpty)
        {
            return new ReviewSaveResult(DraftSaveResult.Invalid(errors), null);
        }

        var draft = await store.GetDraftAsync(draftId, cancellationToken);
        if (draft is null)
        {
            return new ReviewSaveResult(new DraftSaveResult(DraftSaveOutcome.NotFound), null);
        }

        if (!draft.IsDraft)
        {
            return new ReviewSaveResult(new DraftSaveResult(DraftSaveOutcome.NotADraft), null);
        }

        if (advance == true)
        {
            var before = await readiness.CheckAsync(draftId, remarks, cancellationToken);
            if (before is null)
            {
                return new ReviewSaveResult(new DraftSaveResult(DraftSaveOutcome.NotFound), null);
            }

            if (!before.Ready)
            {
                foreach (var failed in before.Failed)
                {
                    errors.Add(failed.Key == ReadinessRuleKeys.RemarksLength ? AttachmentFields.Remarks : AttachmentFields.Readiness, failed.Message ?? ReadinessFailed);
                }

                return new ReviewSaveResult(DraftSaveResult.Invalid(errors), before);
            }
        }

        var outcome = await store.UpdateRemarksAsync(draftId, input.Version!.Value, remarks, cancellationToken);
        var after = outcome.Outcome == DraftSaveOutcome.Saved ? await readiness.CheckAsync(draftId, cancellationToken) : null;
        return new ReviewSaveResult(new DraftSaveResult(outcome.Outcome, outcome.Saved), after);
    }
}
