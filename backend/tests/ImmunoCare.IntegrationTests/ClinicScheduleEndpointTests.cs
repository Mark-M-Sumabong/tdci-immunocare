using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Create Medical Request Step 3, Module 3: the Clinic &amp; Schedule endpoints with the real validation, availability
/// and recommendation services over fake stores (no database) and a fixed clock, permission checks and denial
/// logging. "Now" is Monday 16 February 2026, 00:00 in Manila.
/// </summary>
public sealed class ClinicScheduleEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const int DraftId = FakeClinicScheduleStore.DefaultDraft;

    private static readonly DateTimeOffset Now = new(2026, 2, 15, 16, 0, 0, TimeSpan.Zero);

    private readonly FakeClinicScheduleStore store = new();
    private readonly FakeClinicLookups lookups = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IClinicScheduleStore>(_ => store);
            services.AddScoped<IClinicLookups>(_ => lookups);
            services.AddSingleton<TimeProvider>(new FixedClock(Now));
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Creator(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(7, 1, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

    private static object Body(
        string mode = "advance",
        int? clinicId = FakeClinicScheduleStore.HealthFirst,
        string? date = "2026-02-20",
        string? time = "08:30",
        bool? acknowledged = null,
        uint? version = 884213) => new
    {
        version,
        mode,
        clinicId,
        appointmentDate = date,
        appointmentStartTime = time,
        scheduleWarningsAcknowledged = acknowledged,
    };

    private static Task<HttpResponseMessage> Put(HttpClient client, object body, int id = DraftId) =>
        client.PutAsJsonAsync($"/api/medical-requests/drafts/{id}/clinic-schedule", body);

    private static async Task<(Dictionary<string, string[]> Errors, JsonElement Body)> Errors(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var errors = body.GetProperty("errors").EnumerateObject()
            .ToDictionary(e => e.Name, e => e.Value.EnumerateArray().Select(m => m.GetString()!).ToArray());
        return (errors, body);
    }

    private static string[] Codes(JsonElement warnings) => warnings.EnumerateArray().Select(w => w.GetProperty("code").GetString()!).ToArray();

    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", "/api/medical-requests/lookups/clinics?serviceTypeIds=1" },
        { "GET", $"/api/medical-requests/lookups/clinics/{FakeClinicScheduleStore.HealthFirst}" },
        { "GET", $"/api/medical-requests/lookups/clinics/{FakeClinicScheduleStore.HealthFirst}/availability?month=2026-02" },
        { "GET", $"/api/medical-requests/lookups/clinics/{FakeClinicScheduleStore.HealthFirst}/slots?date=2026-02-20" },
        { "GET", $"/api/medical-requests/recommendations/schedule?draftId={DraftId}" },
        { "PUT", $"/api/medical-requests/drafts/{DraftId}/clinic-schedule" },
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task WithoutCreate_IsForbidden_Logged_AndTouchesNothing(string method, string path)
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(9, 1, Permissions.MedicalRequestsView, Permissions.ClinicsView);

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(Body()) });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, store.Calls + lookups.Calls);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(AccessEvents.AccessDenied, entry.Event);
        Assert.EndsWith("needs medical-requests.create", entry.Detail);
    }

    [Fact]
    public async Task WithoutView_IsForbidden_AndLogged()
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(9, 1, Permissions.MedicalRequestsCreate);

        var response = await Put(client, Body());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("PUT api/medical-requests/drafts/{id:int}/clinic-schedule: needs medical-requests.view", Assert.Single(Log(host).Entries).Detail);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task Advance_AnOpenSlot_IsSaved_WithTheClinicsZone_AndNoWarnings()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await Put(client, Body());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(884214u, saved.GetProperty("version").GetUInt32());
        Assert.Equal("Draft", saved.GetProperty("status").GetString());
        Assert.Empty(saved.GetProperty("warnings").EnumerateArray());
        Assert.Equal((DraftId, 884213u), (store.LastUpdateId, store.LastUpdateVersion));
        Assert.Equal(
            new ClinicScheduleDetails(FakeClinicScheduleStore.HealthFirst, new DateOnly(2026, 2, 20), new TimeOnly(8, 30), "Asia/Manila", false),
            store.LastDetails);
        // The capacity was counted for the requested slot, without this draft.
        Assert.Equal(DraftId, store.LastExcludedDraft);
    }

    [Fact]
    public async Task Draft_SavesAClinicAlone_AndDoesntCheckTheSlot()
    {
        using var host = Host();
        using var client = Creator(host);

        Assert.Equal(HttpStatusCode.OK, (await Put(client, Body(mode: "draft", date: null, time: null))).StatusCode);
        Assert.Equal(new ClinicScheduleDetails(FakeClinicScheduleStore.HealthFirst, null, null, null, false), store.LastDetails);

        // A full slot is only a preference in a draft.
        Assert.Equal(HttpStatusCode.OK, (await Put(client, Body(mode: "draft", time: "09:00"))).StatusCode);
    }

    [Fact]
    public async Task Advance_Missing_AndEmpty_UseTheContractKeys()
    {
        using var host = Host();
        using var client = Creator(host);

        var (missing, _) = await Errors(await Put(client, Body(clinicId: null, date: null, time: null)));
        Assert.Equal([ClinicScheduleValidator.ChooseClinic], missing["clinicId"]);
        Assert.Equal([ClinicScheduleValidator.ChooseDate], missing["appointmentDate"]);
        Assert.Equal([ClinicScheduleValidator.ChooseTime], missing["appointmentStartTime"]);

        var (empty, _) = await Errors(await client.PutAsync($"/api/medical-requests/drafts/{DraftId}/clinic-schedule", JsonContent.Create(new { })));
        Assert.Equal(["mode", "version"], empty.Keys.Order(StringComparer.Ordinal));

        var (badTime, _) = await Errors(await Put(client, Body(time: "9am")));
        Assert.Equal([ClinicScheduleValidator.EnterValidTime], badTime["appointmentStartTime"]);
        Assert.Null(store.LastDetails);
    }

    [Theory]
    [InlineData(FakeClinicScheduleStore.NotAccredited, ClinicScheduleValidator.ClinicUnavailable)]
    [InlineData(FakeClinicScheduleStore.Inactive, ClinicScheduleValidator.ClinicUnavailable)]
    [InlineData(FakeClinicScheduleStore.WellCare, ClinicScheduleValidator.ClinicMissingServices)]
    public async Task Advance_AClinicThatCantTakeTheRequest_IsRefused(int clinicId, string message)
    {
        using var host = Host();
        using var client = Creator(host);

        var (errors, _) = await Errors(await Put(client, Body(clinicId: clinicId)));

        Assert.Equal([message], errors["clinicId"]);
        Assert.Null(store.LastDetails);
    }

    [Theory]
    [InlineData("2026-02-20", "09:00", "appointmentStartTime", ClinicScheduleValidator.SlotTaken)]
    [InlineData("2026-02-20", "12:30", "appointmentStartTime", ClinicScheduleValidator.NotASlot)]
    [InlineData("2026-02-20", "08:15", "appointmentStartTime", ClinicScheduleValidator.NotASlot)]
    [InlineData("2026-02-22", "08:00", "appointmentDate", ClinicScheduleValidator.ClinicClosed)]
    [InlineData("2026-02-25", "08:00", "appointmentDate", ClinicScheduleValidator.ClinicClosed)]
    [InlineData("2026-02-13", "08:00", "appointmentDate", ClinicScheduleValidator.DateInPast)]
    [InlineData("2026-03-02", "08:00", "appointmentDate", ClinicScheduleValidator.DateAfterJoining)]
    public async Task Advance_ASlotThatCantBeBooked_IsRefused(string date, string time, string key, string message)
    {
        using var host = Host();
        using var client = Creator(host);

        var (errors, _) = await Errors(await Put(client, Body(date: date, time: time, acknowledged: true)));

        Assert.Equal([key], errors.Keys);
        Assert.Equal([message], errors[key]);
    }

    [Fact]
    public async Task Advance_Warnings_NeedAnAcknowledgement_WhichIsSaved()
    {
        using var host = Host();
        using var client = Creator(host);

        // Friday 27 February: two days before the joining date (1 March).
        var (errors, body) = await Errors(await Put(client, Body(date: "2026-02-27", time: "08:00")));
        Assert.Equal([ClinicScheduleValidator.AcknowledgeWarnings], errors["scheduleWarningsAcknowledged"]);
        Assert.Equal([ScheduleWarnings.CloseToJoining], Codes(body.GetProperty("warnings")));
        Assert.Equal("2026-03-01", body.GetProperty("warnings")[0].GetProperty("date").GetString());
        Assert.Null(store.LastDetails);

        var response = await Put(client, Body(date: "2026-02-27", time: "08:00", acknowledged: true));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([ScheduleWarnings.CloseToJoining], Codes((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("warnings")));
        Assert.True(store.LastDetails!.WarningsAcknowledged);
    }

    [Fact]
    public async Task Draft_ReportsTheWarnings_ButDoesntNeedThem_Acknowledged()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await Put(client, Body(mode: "draft", date: "2026-02-27", time: "08:00", acknowledged: false));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([ScheduleWarnings.CloseToJoining], Codes((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("warnings")));
        Assert.False(store.LastDetails!.WarningsAcknowledged);
    }

    [Fact]
    public async Task Advance_WithStep2Incomplete_IsRefused()
    {
        using var host = Host();
        store.ServiceCoverageComplete = false;
        using var client = Creator(host);

        var (errors, _) = await Errors(await Put(client, Body()));

        Assert.Equal([ClinicScheduleValidator.CompleteServiceCoverage], errors["serviceTypeIds"]);
    }

    [Theory]
    [InlineData(DraftSaveOutcome.StaleVersion, MedicalRequestsControllerCodes.StaleVersion)]
    [InlineData(DraftSaveOutcome.NotADraft, MedicalRequestsControllerCodes.NotADraft)]
    public async Task Conflicts_CarryACode(DraftSaveOutcome outcome, string code)
    {
        using var host = Host();
        store.UpdateOutcome = outcome;
        using var client = Creator(host);

        var response = await Put(client, Body());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task AnotherClientsDraft_IsNotFound_AndAnotherClientsClinic_IsUnavailable()
    {
        using var host = Host();
        using var client = Creator(host);

        Assert.Equal(HttpStatusCode.NotFound, (await Put(client, Body(), id: 5)).StatusCode);

        var (errors, _) = await Errors(await Put(client, Body(mode: "draft", clinicId: FakeClinicScheduleStore.OtherClients)));
        Assert.Equal([ClinicScheduleValidator.ClinicUnavailable], errors["clinicId"]);
        Assert.Null(store.LastDetails);
    }

    [Fact]
    public async Task Clinics_PassTheQuery_AndRefuseABadOne()
    {
        using var host = Host();
        using var client = Creator(host);

        var page = await client.GetFromJsonAsync<JsonElement>(
            "/api/medical-requests/lookups/clinics?search= health &city=Pasay City&accreditation=DOH&serviceTypeIds=1, 4,1&packageId=3");

        Assert.Equal("HealthFirst Medical Center", Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("name").GetString());
        Assert.Equal(["Pasay City"], page.GetProperty("filters").GetProperty("cities").EnumerateArray().Select(c => c.GetString()));
        var query = lookups.LastQuery!;
        Assert.Equal(("health", "Pasay City", "DOH", 3, 1, ClinicQuery.DefaultPageSize), (query.Search, query.City, query.Accreditation, query.PackageId, query.Page, query.PageSize));
        Assert.Equal([1, 4], query.ServiceTypeIds);

        var (errors, _) = await Errors(await client.GetAsync("/api/medical-requests/lookups/clinics?serviceTypeIds=1,x&pageSize=51"));
        Assert.Equal(["pageSize", "serviceTypeIds"], errors.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AClinicsDetails_OrNotFound()
    {
        using var host = Host();
        using var client = Creator(host);

        var clinic = await client.GetFromJsonAsync<JsonElement>($"/api/medical-requests/lookups/clinics/{FakeClinicScheduleStore.HealthFirst}");
        Assert.Equal("Asia/Manila", clinic.GetProperty("timeZoneId").GetString());
        Assert.Equal("08:00", clinic.GetProperty("hours")[0].GetProperty("opensAt").GetString());
        Assert.Equal(1, clinic.GetProperty("hours")[0].GetProperty("dayOfWeek").GetInt32());

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/medical-requests/lookups/clinics/{FakeClinicScheduleStore.OtherClients}")).StatusCode);
    }

    [Fact]
    public async Task Availability_GivesEveryDayItsStatus()
    {
        using var host = Host();
        using var client = Creator(host);

        var month = await client.GetFromJsonAsync<JsonElement>(
            $"/api/medical-requests/lookups/clinics/{FakeClinicScheduleStore.HealthFirst}/availability?month=2026-02&draftId={DraftId}");

        Assert.Equal("2026-02", month.GetProperty("month").GetString());
        var days = month.GetProperty("days").EnumerateArray().ToDictionary(d => d.GetProperty("date").GetString()!, d => d.GetProperty("status").GetString());
        Assert.Equal(28, days.Count);
        Assert.Equal("past", days["2026-02-13"]);
        Assert.Equal("available", days["2026-02-16"]);
        Assert.Equal("closed", days["2026-02-22"]);
        Assert.Equal("closed", days["2026-02-25"]);
        Assert.Equal("full", days["2026-02-21"]);
        Assert.Equal(DraftId, store.LastExcludedDraft);

        // After the draft's joining date (1 March); without the draft there is no such limit.
        var march = await client.GetFromJsonAsync<JsonElement>(
            $"/api/medical-requests/lookups/clinics/{FakeClinicScheduleStore.HealthFirst}/availability?month=2026-03&draftId={DraftId}");
        Assert.Equal("unavailable", march.GetProperty("days")[1].GetProperty("status").GetString());
        var free = await client.GetFromJsonAsync<JsonElement>(
            $"/api/medical-requests/lookups/clinics/{FakeClinicScheduleStore.HealthFirst}/availability?month=2026-03");
        Assert.Equal("available", free.GetProperty("days")[1].GetProperty("status").GetString());
    }

    [Theory]
    [InlineData(FakeClinicScheduleStore.HealthFirst, "month=2026-13", HttpStatusCode.BadRequest)]
    [InlineData(FakeClinicScheduleStore.HealthFirst, "month=9999-12", HttpStatusCode.BadRequest)]
    [InlineData(FakeClinicScheduleStore.HealthFirst, "", HttpStatusCode.BadRequest)]
    [InlineData(FakeClinicScheduleStore.HealthFirst, "month=2026-02&draftId=0", HttpStatusCode.BadRequest)]
    [InlineData(FakeClinicScheduleStore.HealthFirst, "month=2026-02&draftId=5", HttpStatusCode.NotFound)]
    [InlineData(FakeClinicScheduleStore.NotAccredited, "month=2026-02", HttpStatusCode.NotFound)]
    [InlineData(FakeClinicScheduleStore.OtherClients, "month=2026-02", HttpStatusCode.NotFound)]
    public async Task Availability_BadQueries_AndUnofferedClinics(int clinicId, string query, HttpStatusCode expected)
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.GetAsync($"/api/medical-requests/lookups/clinics/{clinicId}/availability?{query}");

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Slots_ShowFullAndAvailable_AndNoneOnAClosedDay()
    {
        using var host = Host();
        using var client = Creator(host);

        var friday = await client.GetFromJsonAsync<JsonElement>(
            $"/api/medical-requests/lookups/clinics/{FakeClinicScheduleStore.HealthFirst}/slots?date=2026-02-20");
        var slots = friday.GetProperty("slots").EnumerateArray().ToDictionary(s => s.GetProperty("startTime").GetString()!, s => s.GetProperty("status").GetString());
        Assert.Equal(16, slots.Count);
        Assert.Equal("available", slots["08:00"]);
        Assert.Equal("full", slots["09:00"]);
        Assert.False(slots.ContainsKey("12:00"));
        Assert.Equal("16:30", slots.Keys.Last());

        var sunday = await client.GetFromJsonAsync<JsonElement>(
            $"/api/medical-requests/lookups/clinics/{FakeClinicScheduleStore.HealthFirst}/slots?date=2026-02-22");
        Assert.Empty(sunday.GetProperty("slots").EnumerateArray());

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(
            $"/api/medical-requests/lookups/clinics/{FakeClinicScheduleStore.HealthFirst}/slots?date=20-02-2026")).StatusCode);
    }

    [Fact]
    public async Task ScheduleRecommendation_SuggestsTheEarliestSlot_AndChecksTheSavedSchedule()
    {
        using var host = Host();
        using var client = Creator(host);

        var empty = await client.GetFromJsonAsync<JsonElement>($"/api/medical-requests/recommendations/schedule?draftId={DraftId}");
        Assert.False(empty.GetProperty("optimal").GetBoolean());
        Assert.Empty(empty.GetProperty("checks").EnumerateArray());
        var suggestion = empty.GetProperty("suggestion");
        Assert.Equal(FakeClinicScheduleStore.HealthFirst, suggestion.GetProperty("clinic").GetProperty("id").GetInt32());
        Assert.Equal(("2026-02-16", "08:00"), (suggestion.GetProperty("date").GetString(), suggestion.GetProperty("startTime").GetString()));

        store.Saved = (FakeClinicScheduleStore.HealthFirst, new DateOnly(2026, 2, 16), new TimeOnly(8, 0));
        var optimal = await client.GetFromJsonAsync<JsonElement>($"/api/medical-requests/recommendations/schedule?draftId={DraftId}");
        Assert.True(optimal.GetProperty("optimal").GetBoolean());
        Assert.Equal(
            [ScheduleRecommendationRules.ShortestWait, ScheduleRecommendationRules.AccreditedForServices, ScheduleRecommendationRules.WithinTarget],
            optimal.GetProperty("checks").EnumerateArray().Select(c => c.GetProperty("code").GetString()));
        Assert.Equal(JsonValueKind.Null, optimal.GetProperty("suggestion").ValueKind);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/medical-requests/recommendations/schedule?draftId=5")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/medical-requests/recommendations/schedule")).StatusCode);
    }

    private sealed class FakeClinicLookups : IClinicLookups
    {
        public int Calls { get; private set; }

        public ClinicQuery? LastQuery { get; private set; }

        public Task<ClinicPage> ListAsync(ClinicQuery query, CancellationToken cancellationToken)
        {
            Calls++;
            LastQuery = query;
            var doh = new ClinicTag("DOH", "Department of Health");
            return Task.FromResult(new ClinicPage(
                [new ClinicOption(FakeClinicScheduleStore.HealthFirst, "HealthFirst Medical Center", "Pasay City", true, [doh], [new ClinicServiceView(1, "PEME", "PEME")])],
                query.Page,
                query.PageSize,
                false,
                new ClinicFilterOptions(["Pasay City"], [doh])));
        }

        public Task<ClinicDetails?> GetAsync(int clinicId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(clinicId == FakeClinicScheduleStore.HealthFirst
                ? new ClinicDetails(
                    clinicId, "HealthFirst Medical Center", "Pasay City", null, null, null, true, true, "Asia/Manila", 30, [], [],
                    [new OpeningHoursView(1, "08:00", "12:00"), new OpeningHoursView(1, "13:00", "17:00")])
                : null);
        }
    }
}

/// <summary>
/// Step 3's store without a database. The caller's draft (1913 unless given) has the PEME service and package
/// (4 working days), target 15 March 2026 and joining date 1 March 2026. HealthFirst (7) is open Monday to Friday
/// 08:00–12:00 and 13:00–17:00 and Saturday 08:00–12:00 with 30-minute slots for 4, closed on 25 February; its
/// 09:00 slot on 20 February and every Saturday slot on 21 February are full. WellCare (8) has no PEME; 9 isn't
/// accredited, 10 is inactive, and 99 belongs to another client.
/// </summary>
internal sealed class FakeClinicScheduleStore(int ownDraft = FakeClinicScheduleStore.DefaultDraft) : IClinicScheduleStore
{
    public const int DefaultDraft = 1913;
    public const int HealthFirst = 7;
    public const int WellCare = 8;
    public const int NotAccredited = 9;
    public const int Inactive = 10;
    public const int OtherClients = 99;
    private const int Peme = 1;
    private const int Vaccination = 4;

    private static readonly OpeningInterval Morning = new(new TimeOnly(8, 0), new TimeOnly(12, 0));
    private static readonly OpeningInterval Afternoon = new(new TimeOnly(13, 0), new TimeOnly(17, 0));

    private static readonly IReadOnlyDictionary<DayOfWeek, IReadOnlyList<OpeningInterval>> Hours =
        new Dictionary<DayOfWeek, IReadOnlyList<OpeningInterval>>
        {
            [DayOfWeek.Monday] = [Morning, Afternoon],
            [DayOfWeek.Tuesday] = [Morning, Afternoon],
            [DayOfWeek.Wednesday] = [Morning, Afternoon],
            [DayOfWeek.Thursday] = [Morning, Afternoon],
            [DayOfWeek.Friday] = [Morning, Afternoon],
            [DayOfWeek.Saturday] = [Morning],
        };

    private static readonly ClinicCalendarFacts Calendar =
        new("Asia/Manila", 30, 4, Hours, new HashSet<DateOnly> { new(2026, 2, 25) });

    private static readonly IReadOnlyList<ClinicFacts> Clinics =
    [
        new(HealthFirst, "HealthFirst Medical Center", "Pasay City", true, true, [Peme, Vaccination], Calendar),
        new(WellCare, "WellCare Family Medical Clinic", "Makati City", true, true, [Vaccination], Calendar),
        new(NotAccredited, "Unaccredited Clinic", "Pasay City", true, false, [Peme], Calendar),
        new(Inactive, "Closed Down Clinic", "Pasay City", false, true, [Peme], Calendar),
    ];

    public int Calls { get; private set; }

    public bool ServiceCoverageComplete { get; set; } = true;

    public DraftSaveOutcome UpdateOutcome { get; set; } = DraftSaveOutcome.Saved;

    public ClinicScheduleDetails? LastDetails { get; private set; }

    public int? LastUpdateId { get; private set; }

    public uint? LastUpdateVersion { get; private set; }

    public int? LastExcludedDraft { get; private set; }

    /// <summary>The draft's saved Step 3 values, if any.</summary>
    public (int ClinicId, DateOnly Date, TimeOnly Time)? Saved { get; set; }

    private DraftScheduleFacts Facts => new(
        new ScheduleWarningFacts(new DateOnly(2026, 3, 15), 4, new DateOnly(2026, 3, 1)),
        ServiceCoverageComplete ? [Peme] : [],
        ServiceCoverageComplete ? ["PEME"] : [],
        ServiceCoverageComplete);

    public Task<DraftScheduleFacts?> GetDraftFactsAsync(int draftId, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(draftId == ownDraft ? Facts : null);
    }

    public Task<ClinicFacts?> GetClinicAsync(int clinicId, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(Clinics.SingleOrDefault(c => c.Id == clinicId));
    }

    public Task<IReadOnlyList<ClinicFacts>> ListOfferedClinicsAsync(IReadOnlyCollection<int> serviceTypeIds, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult<IReadOnlyList<ClinicFacts>>(
            Clinics.Where(c => c.IsOffered && Clinic.OffersAll(c.ServiceTypeIds, serviceTypeIds)).OrderBy(c => c.Name, StringComparer.Ordinal).ToList());
    }

    public Task<SlotBookings> CountBookingsAsync(
        IReadOnlyCollection<int> clinicIds, DateOnly from, DateOnly to, int? excludeDraftId, CancellationToken cancellationToken)
    {
        Calls++;
        LastExcludedDraft = excludeDraftId;
        var counts = new Dictionary<(int, DateOnly, TimeOnly), int> { [(HealthFirst, new DateOnly(2026, 2, 20), new TimeOnly(9, 0))] = 4 };
        foreach (var start in Calendar.SlotsOn(new DateOnly(2026, 2, 21)))
        {
            counts[(HealthFirst, new DateOnly(2026, 2, 21), start)] = 4;
        }

        return Task.FromResult(new SlotBookings(counts));
    }

    public Task<DraftUpdateOutcome> UpdateAsync(int draftId, uint version, ClinicScheduleDetails details, CancellationToken cancellationToken)
    {
        Calls++;
        (LastUpdateId, LastUpdateVersion, LastDetails) = (draftId, version, details);
        return Task.FromResult(UpdateOutcome == DraftSaveOutcome.Saved
            ? new DraftUpdateOutcome(DraftSaveOutcome.Saved, new DraftSaved(draftId, "MR-2026-000123", MedicalRequestStage.Draft, version + 1))
            : new DraftUpdateOutcome(UpdateOutcome));
    }

    public Task<StoredClinicSchedule?> GetStoredAsync(int draftId, CancellationToken cancellationToken)
    {
        Calls++;
        if (draftId != ownDraft)
        {
            return Task.FromResult<StoredClinicSchedule?>(null);
        }

        var clinic = Saved is { } saved ? Clinics.Single(c => c.Id == saved.ClinicId) : null;
        return Task.FromResult<StoredClinicSchedule?>(new StoredClinicSchedule(
            clinic, Saved?.Date, Saved?.Time, clinic is null ? null : clinic.Calendar.TimeZoneId, false, Facts));
    }
}

/// <summary>A clock that always says the same instant.</summary>
internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
