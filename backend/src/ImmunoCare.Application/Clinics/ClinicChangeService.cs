using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Clinics;

/// <summary>
/// Every change of a clinic (docs/architecture/clinic-management.md, section 3). Each locks the clinic, checks the version it
/// was made on, then the rules, and saves everything or nothing. No appointment is ever moved.
/// </summary>
public sealed partial class ClinicChangeService(
    IClinicChangeStore store, IWorkingCalendars calendars, ICurrentUser currentUser, TimeProvider clock) : IClinicChanges
{
    public const int MaxAccreditations = 30;

    public const string KeyRequired = "Send an Idempotency-Key header with a new UUID.";
    public const string VersionRequired = "Send the version you are looking at.";
    public const string EnterName = "Enter a name.";
    public const string EnterCity = "Enter a city.";
    public const string InvalidEmail = "Enter a valid email address.";
    public const string ChooseStatus = "Choose whether it is active and whether it is accredited.";
    public const string SameStatus = "The clinic has this status already.";
    public const string EnterReason = "Enter a reason.";
    public const string SendAccreditations = "Send the accreditations, or an empty list for none.";
    public const string WrongAccreditation = "Each accreditation needs a name and a code with capital letters, digits and hyphens.";
    public const string SameAccreditation = "Each code can be used once.";
    public const string ClosurePassed = "This day has passed, so it stays in the clinic's history.";
    public const string ContactExists = "This clinic already has a contact with this name.";
    public const string ChooseActive = "Choose whether the contact is active.";
    public const string ChooseKind = "Choose a bundle or a single price.";
    public const string ChooseDate = "Choose a date.";

    public static readonly string TooManyAccreditations = $"Enter at most {MaxAccreditations} accreditations.";

    [GeneratedRegex("^[A-Z0-9-]+$")]
    private static partial Regex AccreditationCode();

    /// <summary>One change under way.</summary>
    private sealed record Work(IClinicChangeSession Session, Clinic Clinic, ClinicFacts Facts, FieldErrors Errors, DateTimeOffset Now)
    {
        /// <summary>On the clinic's clock.</summary>
        public DateOnly LocalToday => LocalNow.In(Facts.Calendar.TimeZoneId, Now).Today;

        /// <summary>The added or changed row, read after saving.</summary>
        public Func<int?> Subject { get; set; } = () => null;

        /// <summary>Requests whose appointment stops fitting.</summary>
        public IReadOnlyCollection<int> Affected { get; set; } = [];
    }

    // ---- The clinic ----

    public async Task<ClinicChangeResult> CreateAsync(NewClinicInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (Key(idempotencyKey, 0, input, errors) is not { } key)
        {
            return ClinicChangeResult.Invalid(errors);
        }

        await using var session = await store.BeginAsync(cancellationToken);
        if (await ReplayAsync(session, key, cancellationToken) is { } replay)
        {
            return replay;
        }

        var clinic = new Clinic { ClientId = session.ClientId, Name = "", City = "", IsAccredited = false };
        SetDetails(clinic, new ClinicDetailsInput(input.Name, input.City, input.Address, input.Phone, input.Email, input.TimeZoneId), errors);
        var empty = new ClinicFacts(0, "", "", true, false, [], new ClinicCalendarFacts("", 0, 0, new Dictionary<DayOfWeek, IReadOnlyList<OpeningInterval>>(), new HashSet<DateOnly>()));
        var facts = ClinicProposals.WithSchedule(
            empty, input.Hours, input.SlotLengthMinutes ?? Clinic.DefaultSlotLengthMinutes, input.CapacityPerSlot ?? Clinic.DefaultCapacityPerSlot, errors);
        facts = ClinicProposals.WithServices(facts, input.ServiceTypeIds, await session.ActiveServiceTypesAsync(cancellationToken), errors);
        if (!errors.IsEmpty)
        {
            return ClinicChangeResult.Invalid(errors);
        }

        if (await session.NameTakenAsync(clinic.Name, null, cancellationToken))
        {
            return ClinicChangeResult.Conflict(ClinicChangeCodes.NameTaken);
        }

        SetServices(clinic, facts);
        SetSchedule(clinic, facts.Calendar);
        session.Add(clinic);
        return new(ClinicChangeOutcome.Done, await session.CommitAsync(clinic, () => null, key, cancellationToken));
    }

    public Task<ClinicChangeResult> SetDetailsAsync(int clinicId, ClinicDetailsInput input, CancellationToken cancellationToken) =>
        ChangeAsync(clinicId, input.Version, async work =>
        {
            var (name, zone) = (work.Clinic.Name, work.Clinic.TimeZoneId);
            SetDetails(work.Clinic, input, work.Errors);
            if (!work.Errors.IsEmpty)
            {
                return null;
            }

            if (work.Clinic.TimeZoneId != zone)
            {
                var upcoming = (await AppointmentsAsync(work, cancellationToken)).Where(a => ClinicImpact.IsUpcoming(a, work.Now)).ToList();
                if (!ClinicImpact.MayChangeTimeZone(upcoming, work.Now))
                {
                    return ClinicChangeResult.Conflict(ClinicChangeCodes.HasAppointments, upcoming.Count);
                }
            }

            return work.Clinic.Name != name && await work.Session.NameTakenAsync(work.Clinic.Name, clinicId, cancellationToken)
                ? ClinicChangeResult.Conflict(ClinicChangeCodes.NameTaken)
                : null;
        }, cancellationToken);

    public Task<ClinicChangeResult> SetStatusAsync(int clinicId, ClinicStatusInput input, CancellationToken cancellationToken) =>
        ChangeAsync(clinicId, input.Version, work =>
        {
            var clinic = work.Clinic;
            var reason = Text(input.Reason, ClinicFields.Reason, ClinicStatusChange.ReasonMaxLength, work.Errors, EnterReason);
            if (input is not { Active: { } active, Accredited: { } accredited })
            {
                work.Errors.Add(ClinicFields.Active, ChooseStatus);
                return Continue;
            }

            if ((active, accredited) == (clinic.IsActive, clinic.IsAccredited))
            {
                work.Errors.Add(ClinicFields.Active, SameStatus);
            }

            if (work.Errors.IsEmpty)
            {
                work.Session.Add(new ClinicStatusChange
                {
                    ClientId = clinic.ClientId,
                    ClinicId = clinic.Id,
                    WasActive = clinic.IsActive,
                    WasAccredited = clinic.IsAccredited,
                    IsActive = active,
                    IsAccredited = accredited,
                    Reason = reason!,
                });
                (clinic.IsActive, clinic.IsAccredited) = (active, accredited);
            }

            return Continue;
        }, cancellationToken);

    public Task<ClinicChangeResult> SetAccreditationsAsync(int clinicId, ClinicAccreditationsInput input, CancellationToken cancellationToken) =>
        ChangeAsync(clinicId, input.Version, work =>
        {
            var wanted = Accreditations(input.Accreditations, work.Clinic.ClientId, work.Errors);
            if (work.Errors.IsEmpty)
            {
                Sync(work.Clinic.Accreditations, wanted, a => a.Code, (row, a) => (row.Name, row.Number, row.ExpiresOn) = (a.Name, a.Number, a.ExpiresOn));
            }

            return Continue;
        }, cancellationToken);

    public Task<ClinicChangeResult> SetServicesAsync(int clinicId, ClinicServicesInput input, CancellationToken cancellationToken) =>
        ChangeAsync(clinicId, input.Version, async work =>
        {
            var after = ClinicProposals.WithServices(work.Facts, input.ServiceTypeIds, await work.Session.ActiveServiceTypesAsync(cancellationToken), work.Errors);
            SetServices(work.Clinic, after);
            return await AffectedAsync(work, after, input.AffectedAppointments, cancellationToken);
        }, cancellationToken);

    // ---- The calendar ----

    public Task<ClinicChangeResult> SetScheduleAsync(int clinicId, ClinicWeekInput input, CancellationToken cancellationToken) =>
        ChangeAsync(clinicId, input.Version, async work =>
        {
            var after = ClinicProposals.WithSchedule(work.Facts, input.Hours, input.SlotLengthMinutes, input.CapacityPerSlot, work.Errors);
            if (!work.Errors.IsEmpty)
            {
                return null;
            }

            SetSchedule(work.Clinic, after.Calendar);
            return await AffectedAsync(work, after, input.AffectedAppointments, cancellationToken);
        }, cancellationToken);

    public Task<ClinicChangeResult> AddClosureAsync(int clinicId, ClinicClosureInput input, string? idempotencyKey, CancellationToken cancellationToken) =>
        AddAsync(clinicId, input.Version, input, idempotencyKey, async work =>
        {
            var reason = Text(input.Reason, ClinicFields.Reason, ClinicClosure.ReasonMaxLength, work.Errors);
            var (after, added) = ClinicProposals.WithClosure(work.Facts, input.From, input.To, work.LocalToday, work.Errors);
            work.Clinic.Closures.AddRange(added.Select(day => new ClinicClosure { ClientId = work.Clinic.ClientId, Date = day, Reason = reason }));
            return await AffectedAsync(work, after, input.AffectedAppointments, cancellationToken);
        }, cancellationToken);

    /// <summary>Opening a day again takes no appointment its place, so nothing needs to be agreed to.</summary>
    public Task<ClinicChangeResult> RemoveClosureAsync(int clinicId, int closureId, uint? version, CancellationToken cancellationToken) =>
        ChangeAsync(clinicId, version, work =>
        {
            if (work.Clinic.Closures.SingleOrDefault(c => c.Id == closureId) is not { } closure)
            {
                return Task.FromResult<ClinicChangeResult?>(ClinicChangeResult.NotFound);
            }

            if (closure.Date < work.LocalToday)
            {
                work.Errors.Add(ClinicFields.From, ClosurePassed);
            }
            else
            {
                work.Clinic.Closures.Remove(closure);
            }

            return Continue;
        }, cancellationToken);

    // ---- Contacts ----

    public Task<ClinicChangeResult> AddContactAsync(int clinicId, ClinicPersonInput input, string? idempotencyKey, CancellationToken cancellationToken) =>
        AddAsync(clinicId, input.Version, input, idempotencyKey, async work =>
        {
            var contact = new ClinicContact { ClientId = work.Clinic.ClientId, ClinicId = clinicId, Name = "" };
            SetContact(contact, input with { IsActive = true }, await work.Session.ContactsAsync(clinicId, cancellationToken), work.Errors);
            if (work.Errors.IsEmpty)
            {
                work.Session.Add(contact);
                work.Subject = () => contact.Id;
            }

            return null;
        }, cancellationToken);

    public Task<ClinicChangeResult> SetContactAsync(int clinicId, int contactId, ClinicPersonInput input, CancellationToken cancellationToken) =>
        ChangeAsync(clinicId, input.Version, async work =>
        {
            var contacts = await work.Session.ContactsAsync(clinicId, cancellationToken);
            if (contacts.SingleOrDefault(c => c.Id == contactId) is not { } contact)
            {
                return ClinicChangeResult.NotFound;
            }

            SetContact(contact, input, contacts, work.Errors);
            work.Subject = () => contactId;
            return null;
        }, cancellationToken);

    // ---- Prices ----

    public Task<ClinicChangeResult> AddPriceAsync(int clinicId, NewClinicPriceInput input, string? idempotencyKey, CancellationToken cancellationToken) =>
        AddAsync(clinicId, input.Version, input, idempotencyKey, async work =>
        {
            PriceListItemKind? kind = input.Kind?.Trim().ToLowerInvariant() switch
            {
                "bundle" => PriceListItemKind.Bundle,
                "inclusion" => PriceListItemKind.Inclusion,
                _ => null,
            };
            if (kind is null)
            {
                work.Errors.Add(ClinicFields.Kind, ChooseKind);
            }

            if (input.From is null)
            {
                work.Errors.Add(ClinicFields.From, ChooseDate);
            }

            if (kind is null || input.From is null)
            {
                return null;
            }

            var existing = await work.Session.PricesAsync(clinicId, cancellationToken);
            var covered = input.InclusionIds?.Distinct().ToList() ?? [];
            var item = new ClinicPriceListItem
            {
                ClientId = work.Clinic.ClientId,
                ClinicId = clinicId,
                ItemCode = input.ItemCode?.Trim() ?? "",
                ItemName = input.ItemName?.Trim() ?? "",
                Kind = kind.Value,
                PackageId = input.PackageId ?? 0,
                InclusionId = kind == PriceListItemKind.Inclusion && covered.Count == 1 ? covered[0] : null,
                Price = Price(input.Price),
                EffectiveFrom = input.From.Value,
                SortOrder = existing.Select(i => i.SortOrder).DefaultIfEmpty().Max() + 1,
                CoveredInclusions = kind == PriceListItemKind.Bundle
                    ? [.. covered.Select(id => new ClinicPriceListItemInclusion { ClientId = work.Clinic.ClientId, InclusionId = id })]
                    : [],
            };
            var package = input.PackageId is { } packageId ? await work.Session.PackageAsync(packageId, cancellationToken) : null;
            var outcome = ClinicPriceRules.CheckNew(item, existing, package, await TodayAsync(cancellationToken), work.Errors);
            if (outcome == PriceChange.Done)
            {
                work.Session.Add(item);
                work.Subject = () => item.Id;
            }

            return Refusal(outcome);
        }, cancellationToken);

    public Task<ClinicChangeResult> ChangePriceAsync(
        int clinicId, int itemId, ClinicPriceVersionInput input, string? idempotencyKey, CancellationToken cancellationToken) =>
        AddAsync(clinicId, input.Version, (itemId, input).ToString(), idempotencyKey, async work =>
        {
            var (versions, others) = Item(await work.Session.PricesAsync(clinicId, cancellationToken), itemId);
            if (versions.Count == 0)
            {
                return ClinicChangeResult.NotFound;
            }

            if (input.From is not { } from)
            {
                work.Errors.Add(ClinicFields.From, ChooseDate);
                return null;
            }

            var (outcome, added) = ClinicPriceRules.Change(versions, others, Price(input.Price), from, await TodayAsync(cancellationToken), work.Errors);
            if (added is not null)
            {
                work.Session.Add(added);
                work.Subject = () => added.Id;
            }

            return Refusal(outcome);
        }, cancellationToken);

    public Task<ClinicChangeResult> EndPriceAsync(int clinicId, int itemId, ClinicPriceEndInput input, CancellationToken cancellationToken) =>
        ChangeAsync(clinicId, input.Version, async work =>
        {
            var (versions, _) = Item(await work.Session.PricesAsync(clinicId, cancellationToken), itemId);
            if (versions.Count == 0)
            {
                return ClinicChangeResult.NotFound;
            }

            if (input.From is not { } from)
            {
                work.Errors.Add(ClinicFields.From, ChooseDate);
                return null;
            }

            work.Subject = () => itemId;
            return Refusal(ClinicPriceRules.End(versions, from, await TodayAsync(cancellationToken), work.Errors));
        }, cancellationToken);

    public Task<ClinicChangeResult> WithdrawPriceAsync(int clinicId, int itemId, uint? version, CancellationToken cancellationToken) =>
        ChangeAsync(clinicId, version, async work =>
        {
            var (versions, _) = Item(await work.Session.PricesAsync(clinicId, cancellationToken), itemId);
            if (versions.Count == 0)
            {
                return ClinicChangeResult.NotFound;
            }

            var (outcome, removed) = ClinicPriceRules.Withdraw(versions, await TodayAsync(cancellationToken));
            if (removed is not null)
            {
                await work.Session.RemoveAsync(removed, cancellationToken);
            }

            return Refusal(outcome);
        }, cancellationToken);

    // ---- Contracts ----

    public Task<ClinicChangeResult> AddContractAsync(int clinicId, NewClinicContractInput input, string? idempotencyKey, CancellationToken cancellationToken) =>
        AddAsync(clinicId, input.Version, input, idempotencyKey, async work =>
        {
            foreach (var field in new[] { (Date: input.StartsOn, Name: ClinicFields.StartsOn), (Date: input.EndsOn, Name: ClinicFields.EndsOn) }.Where(d => d.Date is null))
            {
                work.Errors.Add(field.Name, ChooseDate);
            }

            if (input is not { StartsOn: { } starts, EndsOn: { } ends })
            {
                return null;
            }

            var contract = new ClinicContract
            {
                ClientId = work.Clinic.ClientId,
                ClinicId = clinicId,
                Reference = input.Reference?.Trim() ?? "",
                StartsOn = starts,
                EndsOn = ends,
                Notes = Blank(input.Notes),
            };
            var existing = await work.Session.ContractsAsync(clinicId, cancellationToken);
            ClinicContractRules.CheckNew(contract, existing, work.Errors);
            if (!work.Errors.IsEmpty)
            {
                return null;
            }

            if (ClinicContractRules.Overlapping(contract, existing) is not null)
            {
                return ClinicChangeResult.Conflict(ClinicChangeCodes.ContractOverlap);
            }

            work.Session.Add(contract);
            work.Subject = () => contract.Id;
            return null;
        }, cancellationToken);

    public Task<ClinicChangeResult> EndContractAsync(int clinicId, int contractId, ClinicContractEndInput input, CancellationToken cancellationToken) =>
        ChangeAsync(clinicId, input.Version, async work =>
        {
            if ((await work.Session.ContractsAsync(clinicId, cancellationToken)).SingleOrDefault(c => c.Id == contractId) is not { } contract)
            {
                return ClinicChangeResult.NotFound;
            }

            var today = await TodayAsync(cancellationToken);
            if (!ClinicContractRules.CanEnd(contract, today))
            {
                return ClinicChangeResult.Conflict(ClinicChangeCodes.ContractOver);
            }

            if (input.EndedOn is null && contract.StartsOn <= today)
            {
                work.Errors.Add(ClinicFields.EndedOn, ChooseDate);
            }

            ClinicContractRules.End(contract, input.EndedOn ?? today, input.Reason, today, work.Errors);
            work.Subject = () => contractId;
            return null;
        }, cancellationToken);

    // ---- One change ----

    private static readonly Task<ClinicChangeResult?> Continue = Task.FromResult<ClinicChangeResult?>(null);

    private Task<ClinicChangeResult> ChangeAsync(int clinicId, uint? version, Func<Work, Task<ClinicChangeResult?>> change, CancellationToken cancellationToken) =>
        RunAsync(clinicId, version, null, new FieldErrors(), change, cancellationToken);

    private Task<ClinicChangeResult> AddAsync(
        int clinicId, uint? version, object input, string? idempotencyKey, Func<Work, Task<ClinicChangeResult?>> change, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        return RunAsync(clinicId, version, Key(idempotencyKey, clinicId, input, errors), errors, change, cancellationToken);
    }

    /// <param name="change">Null to save what it changed, unless it added errors; otherwise the refusal.</param>
    private async Task<ClinicChangeResult> RunAsync(
        int clinicId, uint? version, (Guid Key, string Fingerprint)? key, FieldErrors errors, Func<Work, Task<ClinicChangeResult?>> change, CancellationToken cancellationToken)
    {
        if (version is null)
        {
            errors.Add(ClinicFields.Version, VersionRequired);
        }

        if (!errors.IsEmpty)
        {
            return ClinicChangeResult.Invalid(errors);
        }

        await using var session = await store.BeginAsync(cancellationToken);
        if (key is { } sent && await ReplayAsync(session, sent, cancellationToken) is { } replay)
        {
            return replay;
        }

        if (await session.LockAsync(clinicId, cancellationToken) is not var (clinic, facts))
        {
            return ClinicChangeResult.NotFound;
        }

        if (clinic.Version != version)
        {
            return ClinicChangeResult.Conflict(ClinicChangeCodes.StaleVersion);
        }

        var work = new Work(session, clinic, facts, errors, clock.GetUtcNow());
        if (await change(work) is { } refusal)
        {
            return refusal.Outcome == ClinicChangeOutcome.Invalid ? ClinicChangeResult.Invalid(errors) : refusal;
        }

        if (!errors.IsEmpty)
        {
            return ClinicChangeResult.Invalid(errors);
        }

        if (work.Affected.Count > 0)
        {
            await session.NotifyAsync(work.Affected, currentUser.UserId!.Value, cancellationToken);
        }

        return new(ClinicChangeOutcome.Done, await session.CommitAsync(clinic, work.Subject, key, cancellationToken));
    }

    /// <summary>
    /// 409 with the number unless the user agreed to exactly as many: what they were shown may have changed since. Only a
    /// change that affects somebody asks.
    /// </summary>
    private static async Task<ClinicChangeResult?> AffectedAsync(Work work, ClinicFacts after, int? agreed, CancellationToken cancellationToken)
    {
        if (!work.Errors.IsEmpty)
        {
            return null;
        }

        var affected = ClinicImpact.Of(work.Facts, after, await AppointmentsAsync(work, cancellationToken), work.Now).Affected;
        work.Affected = [.. affected.Select(a => a.RequestId)];
        return affected.Count > 0 && affected.Count != agreed ? ClinicChangeResult.Conflict(ClinicChangeCodes.AppointmentsAffected, affected.Count) : null;
    }

    /// <summary>From yesterday on, which is early enough in any time zone.</summary>
    private static Task<IReadOnlyList<ClinicAppointment>> AppointmentsAsync(Work work, CancellationToken cancellationToken) =>
        work.Session.AppointmentsAsync(work.Clinic.Id, DateOnly.FromDateTime(work.Now.UtcDateTime).AddDays(-1), cancellationToken);

    private async Task<ClinicChangeResult?> ReplayAsync(IClinicChangeSession session, (Guid Key, string Fingerprint) sent, CancellationToken cancellationToken)
    {
        if (await session.ByKeyAsync(sent.Key, cancellationToken) is not { } earlier)
        {
            return null;
        }

        return earlier.Fingerprint == sent.Fingerprint && await session.LockAsync(earlier.ClinicId, cancellationToken) is var (clinic, _)
            ? new(ClinicChangeOutcome.Replayed, new ClinicChangeView(clinic.Id, earlier.SubjectId, clinic.Version))
            : ClinicChangeResult.Conflict(ClinicChangeCodes.KeyReused);
    }

    /// <summary>Null with an error when the header isn't a UUID.</summary>
    private (Guid Key, string Fingerprint)? Key(string? idempotencyKey, int clinicId, object input, FieldErrors errors)
    {
        if (!Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) || key == Guid.Empty)
        {
            errors.Add(ClinicFields.IdempotencyKey, KeyRequired);
            return null;
        }

        var sent = JsonSerializer.SerializeToUtf8Bytes(new { By = currentUser.UserId, Clinic = clinicId, What = input.GetType().Name, Input = input });
        return (key, Convert.ToHexString(SHA256.HashData(sent)));
    }

    private async Task<DateOnly> TodayAsync(CancellationToken cancellationToken) => (await calendars.GetAsync(cancellationToken)).DateOf(clock.GetUtcNow());

    private static ClinicChangeResult? Refusal(PriceChange outcome) => outcome switch
    {
        PriceChange.Done => null,
        PriceChange.Invalid => new ClinicChangeResult(ClinicChangeOutcome.Invalid),
        PriceChange.Overlap => ClinicChangeResult.Conflict(ClinicChangeCodes.PriceOverlap),
        _ => ClinicChangeResult.Conflict(ClinicChangeCodes.PriceStarted),
    };

    private static (IReadOnlyList<ClinicPriceListItem> Versions, IReadOnlyList<ClinicPriceListItem> Others) Item(IReadOnlyList<ClinicPriceListItem> all, int itemId)
    {
        var code = all.SingleOrDefault(i => i.Id == itemId)?.ItemCode;
        return ([.. all.Where(i => i.ItemCode == code)], [.. all.Where(i => i.ItemCode != code)]);
    }

    // ---- What was sent ----

    private static void SetDetails(Clinic clinic, ClinicDetailsInput input, FieldErrors errors)
    {
        clinic.Name = Text(input.Name, ClinicFields.Name, Clinic.NameMaxLength, errors, EnterName) ?? "";
        clinic.City = Text(input.City, ClinicFields.City, Clinic.CityMaxLength, errors, EnterCity) ?? "";
        clinic.Address = Text(input.Address, ClinicFields.Address, Clinic.AddressMaxLength, errors);
        clinic.Phone = Text(input.Phone, ClinicFields.Phone, Clinic.PhoneMaxLength, errors);
        clinic.Email = Email(input.Email, errors);
        clinic.TimeZoneId = input.TimeZoneId?.Trim() ?? "";
        ClinicScheduleRules.CheckTimeZone(clinic.TimeZoneId, errors);
    }

    private static void SetServices(Clinic clinic, ClinicFacts after) => Sync(
        clinic.ServiceTypes,
        [.. after.ServiceTypeIds.Select(id => new ClinicServiceType { ClientId = clinic.ClientId, ServiceTypeId = id })],
        s => s.ServiceTypeId,
        (_, _) => { });

    private static void SetSchedule(Clinic clinic, ClinicCalendarFacts after)
    {
        clinic.SlotLengthMinutes = after.SlotLengthMinutes;
        clinic.CapacityPerSlot = after.CapacityPerSlot;
        Sync(
            clinic.OperatingHours,
            [.. after.Hours.SelectMany(day => day.Value.Select(p => new ClinicOperatingHours
            {
                ClientId = clinic.ClientId, DayOfWeek = day.Key, OpensAt = p.OpensAt, ClosesAt = p.ClosesAt,
            }))],
            h => (h.DayOfWeek, h.OpensAt),
            (row, h) => row.ClosesAt = h.ClosesAt);
    }

    private static void SetContact(ClinicContact contact, ClinicPersonInput input, IEnumerable<ClinicContact> all, FieldErrors errors)
    {
        contact.Name = Text(input.Name, ClinicFields.Name, ClinicContact.NameMaxLength, errors, EnterName) ?? "";
        contact.Title = Text(input.Title, ClinicFields.Title, ClinicContact.TitleMaxLength, errors);
        contact.Email = Email(input.Email, errors);
        contact.Phone = Text(input.Phone, ClinicFields.Phone, Clinic.PhoneMaxLength, errors);
        if (all.Any(c => c != contact && string.Equals(c.Name, contact.Name, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add(ClinicFields.Name, ContactExists);
        }

        if (input.IsActive is { } active)
        {
            contact.IsActive = active;
        }
        else
        {
            errors.Add(ClinicFields.IsActive, ChooseActive);
        }
    }

    private static List<ClinicAccreditation> Accreditations(IReadOnlyList<ClinicAccreditationInput>? sent, int clientId, FieldErrors errors)
    {
        if (sent is null || sent.Count > MaxAccreditations)
        {
            errors.Add(ClinicFields.Accreditations, sent is null ? SendAccreditations : TooManyAccreditations);
            return [];
        }

        var wanted = sent.Select(a => new ClinicAccreditation
        {
            ClientId = clientId,
            Code = a?.Code?.Trim() ?? "",
            Name = a?.Name?.Trim() ?? "",
            Number = Blank(a?.Number),
            ExpiresOn = a?.ExpiresOn,
        }).ToList();
        if (wanted.Exists(a => a.Code.Length > ClinicAccreditation.CodeMaxLength || !AccreditationCode().IsMatch(a.Code)
            || a.Name.Length is 0 or > ClinicAccreditation.NameMaxLength || a.Number?.Length > ClinicAccreditation.NumberMaxLength))
        {
            errors.Add(ClinicFields.Accreditations, WrongAccreditation);
        }
        else if (wanted.DistinctBy(a => a.Code).Count() != wanted.Count)
        {
            errors.Add(ClinicFields.Accreditations, SameAccreditation);
        }

        return wanted;
    }

    /// <summary>Text that isn't an amount becomes one the rules refuse.</summary>
    private static decimal Price(string? text) =>
        decimal.TryParse(text?.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var price) ? price : -1;

    private static string? Email(string? value, FieldErrors errors)
    {
        var email = Text(value, ClinicFields.Email, Clinic.EmailMaxLength, errors);
        if (email is not null && !errors.Has(ClinicFields.Email) && !(MailAddress.TryCreate(email, out var address) && address.Address == email))
        {
            errors.Add(ClinicFields.Email, InvalidEmail);
        }

        return email;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <param name="required">The error when it is empty; null for a field that may be.</param>
    private static string? Text(string? value, string field, int maxLength, FieldErrors errors, string? required = null)
    {
        var text = Blank(value);
        if (text is null && required is not null)
        {
            errors.Add(field, required);
        }
        else if (text?.Length > maxLength)
        {
            errors.Add(field, MedicalRequestDraftValidator.TooLong(maxLength));
        }

        return text;
    }

    /// <summary>Makes the rows the wanted ones by key: updates those that stay, so their history goes on, adds and removes the rest.</summary>
    private static void Sync<TRow, TKey>(List<TRow> rows, IReadOnlyList<TRow> wanted, Func<TRow, TKey> key, Action<TRow, TRow> update)
        where TKey : notnull
    {
        var byKey = wanted.ToDictionary(key);
        rows.RemoveAll(row => !byKey.ContainsKey(key(row)));
        foreach (var row in rows)
        {
            update(row, byKey[key(row)]);
            byKey.Remove(key(row));
        }

        rows.AddRange(byKey.Values);
    }
}
