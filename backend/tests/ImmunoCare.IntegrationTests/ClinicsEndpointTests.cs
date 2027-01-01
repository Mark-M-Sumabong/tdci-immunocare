using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Clinics;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Clinic Management over HTTP (clinic-management.md, sections 4 and 6): permissions, parameters, the access log, prices only
/// with view-cost and names only on requests the viewer may open. The real service over an in-memory store.
/// </summary>
public sealed class ClinicsEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/clinics";

    // Monday, 09:00 in Manila.
    private static readonly DateTimeOffset Now = new(2031, 6, 16, 1, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2031, 6, 16);
    private readonly World world = new();

    private WebApplicationFactory<Program> Host() => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.AddSingleton<IClinicDirectoryStore>(world);
        services.AddSingleton<IWorkingCalendars>(world);
        services.AddSingleton<TimeProvider>(new FixedClock(Now));
    }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Viewer(WebApplicationFactory<Program> host, params string[] permissions) =>
        host.CreateClient().SignedInAs(7, 1, [Permissions.ClinicsView, .. permissions]);

    private static async Task<JsonElement> Body(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static TheoryData<string> Paths => ["", "/summary", "/filters", "/export.csv", "/5", "/5/calendar", "/5/appointments", "/5/prices", "/5/contracts"];

    [Theory]
    [MemberData(nameof(Paths))]
    public async Task EveryEndpoint_NeedsASignIn_AndClinicsView(string path)
    {
        await using var host = Host();
        string[] others = [.. Permissions.All.Select(p => p.Code).Where(p => p != Permissions.ClinicsView)];

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().GetAsync(Base + path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.CreateClient().SignedInAs(7, 1, others).GetAsync(Base + path)).StatusCode);
        Assert.Equal(0, world.Reads);
    }

    [Fact]
    public async Task WithoutViewCost_NoAnswerOrExport_TellsAnythingAboutPrices()
    {
        await using var host = Host();
        var viewer = Viewer(host, Permissions.MedicalRequestsView);
        foreach (var path in new[] { "", "/summary", "/filters", "/export.csv", "/5", "/5/calendar", "/5/appointments", "/5/contracts" })
        {
            var response = await viewer.GetAsync(Base + path);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.DoesNotContain("price", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        }

        Assert.False(world.PricesRead);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{Base}/5/prices")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await viewer.GetAsync($"{Base}?attention=no-prices")).StatusCode);
    }

    [Fact]
    public async Task WithViewCost_AMissingPriceIsMentioned_AndAmountsAreText()
    {
        await using var host = Host();
        var viewer = Viewer(host, Permissions.MedicalRequestsViewCost);

        Assert.Equal(["appointments-affected", "no-prices"], (await Body(await viewer.GetAsync($"{Base}?attention=no-prices"))).GetProperty("items")[0].GetProperty("attention").EnumerateArray().Select(a => a.GetString()));
        var prices = await Body(await viewer.GetAsync($"{Base}/5/prices"));
        Assert.Equal("""[{"id":31,"name":"Executive"}]""", prices.GetProperty("unpricedPackages").GetRawText());
        var item = prices.GetProperty("items")[0];
        Assert.Equal(("current", "bundle"), (item.GetProperty("status").GetString(), item.GetProperty("kind").GetString()));
        Assert.Equal("""[{"id":1,"name":"Chest X-ray"},{"id":2,"name":"Dental"}]""", item.GetProperty("covers").GetRawText());
        Assert.Equal(
            """[{"id":12,"version":2,"price":"2600.00","currency":"PHP","from":"2031-07-01","lastDay":null,"status":"upcoming"},{"id":11,"version":1,"price":"2500.50","currency":"PHP","from":"2030-01-01","lastDay":"2031-06-30","status":"current"}]""",
            item.GetProperty("versions").GetRawText());
    }

    [Fact]
    public async Task OpeningAClinic_ShowsItsDetails_AndIsLogged()
    {
        await using var host = Host();
        var body = await Body(await Viewer(host).GetAsync($"{Base}/5"));

        Assert.Equal((42u, "Asia/Manila", "2031-06-16"), (body.GetProperty("version").GetUInt32(), body.GetProperty("timeZoneId").GetString(), body.GetProperty("today").GetString()));
        Assert.Equal("""[{"day":"monday","opensAt":"08:00","closesAt":"10:00"},{"day":"sunday","opensAt":"08:00","closesAt":"09:00"}]""", body.GetProperty("hours").GetRawText());
        Assert.Equal((2, 1), (body.GetProperty("upcomingAppointments").GetInt32(), body.GetProperty("affectedAppointments").GetInt32()));
        Assert.Equal("Cara Contact", body.GetProperty("contacts")[0].GetProperty("name").GetString());
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.ClinicViewed, "clinic 5", null), (entry.Event, entry.Detail, entry.SubjectIds));
    }

    [Fact]
    public async Task Appointments_NameOnlyWhoTheViewerMayOpen_AndLogThem()
    {
        await using var host = Host();

        var body = await Body(await Viewer(host, Permissions.MedicalRequestsView).GetAsync($"{Base}/5/appointments"));
        Assert.Equal((1, 1), (body.GetProperty("total").GetInt32(), body.GetProperty("hidden").GetInt32()));
        var row = Assert.Single(body.GetProperty("items").EnumerateArray());
        Assert.Equal(("Aquino, Alvin", "closed", "09:00"), (row.GetProperty("name").GetString(), row.GetProperty("problem").GetString(), row.GetProperty("startTime").GetString()));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.ClinicAppointmentsListed, "clinic 5, page 1: 1 appointments"), (entry.Event, entry.Detail));
        Assert.Equal([8], entry.SubjectIds!);

        // Without medical-requests.view: numbers only, and nobody was shown.
        body = await Body(await Viewer(host).GetAsync($"{Base}/5/appointments"));
        Assert.Equal((0, 2, 0), (body.GetProperty("total").GetInt32(), body.GetProperty("hidden").GetInt32(), body.GetProperty("items").GetArrayLength()));
        Assert.Single(Log(host).Entries);
    }

    [Fact]
    public async Task TheImpactOfAChange_NamesOnlyWhoTheViewerMayOpen_AndIsLogged()
    {
        await using var host = Host();
        // Open on Mondays until 09:00 only, so 09:00 on the 30th is no slot any more; the 23rd was closed before.
        var change = new { schedule = new { hours = new[] { new { day = "Monday", opensAt = "08:00", closesAt = "09:00" } }, slotLengthMinutes = 60, capacityPerSlot = 1 }, status = new { active = false, accredited = true } };
        var viewer = Viewer(host, Permissions.ClinicsManage, Permissions.MedicalRequestsView);

        Assert.Equal("""{"affected":1,"items":[],"hidden":1,"overbookedSlots":0,"openRequests":4}""", (await Body(await viewer.PostAsJsonAsync($"{Base}/5/impact", change))).GetRawText());
        Assert.Empty(Log(host).Entries);

        world.Openable = 102;
        var body = await Body(await viewer.PostAsJsonAsync($"{Base}/5/impact", change));
        Assert.Equal(("Aquino, Alvin", "not-a-slot", 0), (body.GetProperty("items")[0].GetProperty("name").GetString(), body.GetProperty("items")[0].GetProperty("problem").GetString(), body.GetProperty("hidden").GetInt32()));
        Assert.Equal("clinic 5, a change's impact: 1 appointments", Assert.Single(Log(host).Entries).Detail);

        Assert.Equal(HttpStatusCode.Forbidden, (await Viewer(host, Permissions.MedicalRequestsView).PostAsJsonAsync($"{Base}/5/impact", change)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await viewer.PostAsJsonAsync($"{Base}/5/impact", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await viewer.PostAsJsonAsync($"{Base}/5/impact", new { closure = new { from = "2031-06-15" } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.PostAsJsonAsync($"{Base}/6/impact", change)).StatusCode);
    }

    [Theory]
    [InlineData("/5")]
    [InlineData("/5/appointments")]
    [InlineData("/export.csv")]
    public async Task WhenTheAccessLogFails_NothingIsSent(string path)
    {
        await using var host = Host();
        Log(host).FailWith = new InvalidOperationException("Down");

        var response = await Viewer(host, Permissions.MedicalRequestsView).GetAsync(Base + path);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("Harbor", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TheCalendar_ShowsEachDay_WithItsClosureAndSlots()
    {
        await using var host = Host();
        var body = await Body(await Viewer(host).GetAsync($"{Base}/5/calendar"));

        Assert.Equal(("2031-06", true, 30), (body.GetProperty("month").GetString(), body.GetProperty("offered").GetBoolean(), body.GetProperty("days").GetArrayLength()));
        Assert.Equal("""{"date":"2031-06-15","status":"past","isClosure":false,"closureReason":null,"booked":0,"capacity":1,"affected":0,"slots":[{"startTime":"08:00","status":"past","booked":0}]}""", body.GetProperty("days")[14].GetRawText());
        Assert.Equal("""{"date":"2031-06-23","status":"closed","isClosure":true,"closureReason":"Fiesta","booked":1,"capacity":0,"affected":1,"slots":[]}""", body.GetProperty("days")[22].GetRawText());
        Assert.Equal("""{"date":"2031-06-30","status":"available","isClosure":false,"closureReason":null,"booked":1,"capacity":2,"affected":0,"slots":[{"startTime":"08:00","status":"available","booked":0},{"startTime":"09:00","status":"full","booked":1}]}""", body.GetProperty("days")[29].GetRawText());
    }

    [Theory]
    [InlineData("?status=closed", "status")]
    [InlineData("?preset=x", "preset")]
    [InlineData("?sort=price", "sort")]
    [InlineData("?pageSize=51", "pageSize")]
    [InlineData("?q=a", "q")]
    [InlineData("/5/calendar?month=2031-13", "month")]
    [InlineData("/5/appointments?page=0", "page")]
    public async Task AWrongParameter_IsNamed_AndNothingIsRead(string query, string field)
    {
        await using var host = Host();
        var response = await Viewer(host).GetAsync(Base + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty(field, out _));
        Assert.Equal(0, world.Reads);
    }

    [Theory]
    [InlineData("/6")]
    [InlineData("/6/calendar")]
    [InlineData("/6/appointments")]
    [InlineData("/6/prices")]
    [InlineData("/6/contracts")]
    public async Task AClinicTheCompanyDoesntHave_IsNotFound_AndNotLogged(string path)
    {
        await using var host = Host();

        Assert.Equal(HttpStatusCode.NotFound, (await Viewer(host, Permissions.MedicalRequestsViewCost).GetAsync(Base + path)).StatusCode);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task TheExport_IsLogged_WithItsFiltersNames()
    {
        await using var host = Host();
        var response = await Viewer(host).GetAsync($"{Base}/export.csv?q=Harbor");

        Assert.Equal(("text/csv", true), (response.Content.Headers.ContentType!.MediaType, response.Headers.CacheControl!.NoStore));
        Assert.Contains("\"Harbor Clinic\",\"Cebu\",\"Active\"", await response.Content.ReadAsStringAsync());
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.ClinicsExported, "export, filters search: 1 clinics"), (entry.Event, entry.Detail));
    }

    /// <summary>Clinic 5 opens Mondays 08:00–10:00 and Sundays 08:00–09:00, one person an hour, and is closed on the 23rd.</summary>
    private sealed class World : IClinicDirectoryStore, IWorkingCalendars
    {
        private const int ServiceId = 3;
        private static readonly DateOnly Closed = Today.AddDays(7);

        public int Reads { get; private set; }

        /// <summary>The request the viewer may open.</summary>
        public int Openable { get; set; } = 101;

        public bool PricesRead { get; private set; }

        public Task<ClinicDirectoryData> LoadAsync(int? clinicId, DateOnly appointmentsFrom, DateOnly? pricesOn, CancellationToken cancellationToken)
        {
            Reads++;
            PricesRead |= pricesOn is not null;
            var facts = new ClinicFacts(5, "Harbor Clinic", "Cebu", true, true, [ServiceId], new ClinicCalendarFacts(
                "Asia/Manila", 60, 1,
                new Dictionary<DayOfWeek, IReadOnlyList<OpeningInterval>>
                {
                    [DayOfWeek.Sunday] = [new(new(8, 0), new(9, 0))],
                    [DayOfWeek.Monday] = [new(new(8, 0), new(10, 0))],
                },
                new HashSet<DateOnly> { Closed }));
            var contract = new ClinicContract { Id = 1, ClientId = 1, ClinicId = 5, Reference = "MSA-1", StartsOn = Today.AddDays(-10), EndsOn = Today.AddDays(400) };
            ClinicAppointment At(int id, DateOnly date) => new(id, MedicalRequestStage.Scheduled, date, new(9, 0), "Asia/Manila", [ServiceId]);
            ClinicAppointment[] appointments = [At(101, Closed), At(102, Closed.AddDays(7))];
            return Task.FromResult(new ClinicDirectoryData(
                clinicId is null or 5 ? [new ClinicRow(facts, "1 Pier Road", null, null, [], [contract])] : [],
                appointments.Where(a => a.Date >= appointmentsFrom).ToLookup(_ => 5),
                [new NamedReference(ServiceId, "PEME")],
                pricesOn is null ? null : new ClinicPriceFacts([new(30, [ServiceId], [1, 2]), new(31, [ServiceId], [3])], Items().ToLookup(i => i.ClinicId))));
        }

        public Task<ClinicExtras?> ExtrasAsync(int clinicId, DateOnly closuresFrom, DateOnly? closuresTo, CancellationToken cancellationToken) =>
            Task.FromResult<ClinicExtras?>(new ClinicExtras(
                42,
                [new ClinicContact { Id = 1, ClientId = 1, ClinicId = 5, Name = "Cara Contact" }],
                [new ClinicClosure { Id = 1, ClientId = 1, ClinicId = 5, Date = Closed, Reason = "Fiesta" }],
                []));

        public Task<IReadOnlyDictionary<int, ClinicAppointmentRequest>> OpenableAsync(int clinicId, DateOnly firstDay, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, ClinicAppointmentRequest>>(
                new Dictionary<int, ClinicAppointmentRequest> { [Openable] = new("IMC-REQ-2031-000101", 8, "CRW-00008", "Aquino", "Alvin") });

        public Task<ClinicPriceList> PricesAsync(int clinicId, CancellationToken cancellationToken) => Task.FromResult(new ClinicPriceList(
            Items(),
            [
                new MedicalPackage
                {
                    Id = 30, ClientId = 1, Code = "STD", Name = "Standard",
                    Inclusions = [new() { Id = 2, Name = "Dental", SortOrder = 2 }, new() { Id = 1, Name = "Chest X-ray", SortOrder = 1 }],
                },
                new MedicalPackage { Id = 31, ClientId = 1, Code = "EXE", Name = "Executive" },
            ]));

        public Task<IReadOnlyList<NamedReference>> ActiveServicesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<NamedReference>>([new(1, "PEME"), new(9, "Dental")]);

        public Task<int> OpenRequestsAsync(int clinicId, CancellationToken cancellationToken) => Task.FromResult(4);

        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), new HashSet<DateOnly>()));

        private static List<ClinicPriceListItem> Items()
        {
            ClinicPriceListItem Version(int id, int version, decimal price, DateOnly from, DateOnly? to) => new()
            {
                Id = id, ClientId = 1, ClinicId = 5, ItemCode = "STD-BUNDLE", ItemName = "Standard bundle", Kind = PriceListItemKind.Bundle, PackageId = 30,
                Price = price, EffectiveFrom = from, EffectiveTo = to, Version = version, CoveredInclusions = [new() { InclusionId = 1 }, new() { InclusionId = 2 }],
            };
            return [Version(11, 1, 2500.5m, new(2030, 1, 1), new(2031, 7, 1)), Version(12, 2, 2600m, new(2031, 7, 1), null)];
        }
    }
}
