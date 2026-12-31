using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Clinics;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Changing clinics over HTTP (clinic-management.md, section 6): who may, what reaches the service and how its answers look.
/// What the changes do is tested on a database (ClinicChangeTests).
/// </summary>
public sealed class ClinicChangesEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly Changes changes = DispatchProxy.Create<IClinicChanges, Changes>() as Changes ?? throw new InvalidOperationException();

    private WebApplicationFactory<Program> Host() => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        services.AddSingleton((IClinicChanges)(object)changes)));

    private static readonly string[] Editor = [Permissions.ClinicsView, Permissions.ClinicsManage];

    public static TheoryData<string, string, string> Endpoints => new()
    {
        { "POST", "", "CreateAsync" },
        { "PATCH", "/5", "SetDetailsAsync" },
        { "PUT", "/5/status", "SetStatusAsync" },
        { "PUT", "/5/accreditations", "SetAccreditationsAsync" },
        { "PUT", "/5/services", "SetServicesAsync" },
        { "PUT", "/5/schedule", "SetScheduleAsync" },
        { "POST", "/5/closures", "AddClosureAsync" },
        { "DELETE", "/5/closures/8?version=3", "RemoveClosureAsync" },
        { "POST", "/5/contacts", "AddContactAsync" },
        { "PATCH", "/5/contacts/8", "SetContactAsync" },
        { "POST", "/5/prices", "AddPriceAsync" },
        { "POST", "/5/prices/8/versions", "ChangePriceAsync" },
        { "POST", "/5/prices/8/end", "EndPriceAsync" },
        { "POST", "/5/prices/8/withdraw", "WithdrawPriceAsync" },
        { "POST", "/5/contracts", "AddContractAsync" },
        { "POST", "/5/contracts/8/end", "EndContractAsync" },
    };

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string method, string path, object? body = null, string? key = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/clinics" + path);
        if (method != "DELETE")
        {
            request.Content = JsonContent.Create(body ?? new { version = 3 });
        }

        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await client.SendAsync(request);
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task EveryChange_NeedsBothPermissions_AndPricesTheCostPermissionToo(string method, string path, string command)
    {
        await using var host = Host();
        string[] needed = path.Contains("/prices") ? [.. Editor, Permissions.MedicalRequestsViewCost] : Editor;

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(host.CreateClient(), method, path)).StatusCode);
        foreach (var missing in needed)
        {
            string[] others = [.. Permissions.All.Select(p => p.Code).Where(p => p != missing)];
            Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(host.CreateClient().SignedInAs(7, 1, others), method, path)).StatusCode);
        }

        Assert.Empty(changes.Calls);
        var response = await SendAsync(host.CreateClient().SignedInAs(7, 1, needed), method, path, key: "the-key");
        Assert.Equal((HttpStatusCode.OK, """{"clinicId":5,"id":8,"version":4}"""), (response.StatusCode, await response.Content.ReadAsStringAsync()));
        var (name, arguments) = Assert.Single(changes.Calls);
        Assert.Equal(command, name);
        if (method == "POST" && !path.EndsWith("/end") && !path.EndsWith("/withdraw"))
        {
            Assert.Contains("the-key", arguments);
        }
    }

    [Theory]
    [InlineData(ClinicChangeCodes.StaleVersion, null)]
    [InlineData(ClinicChangeCodes.NameTaken, null)]
    [InlineData(ClinicChangeCodes.AppointmentsAffected, 3)]
    [InlineData(ClinicChangeCodes.HasAppointments, 2)]
    [InlineData(ClinicChangeCodes.PriceOverlap, null)]
    [InlineData(ClinicChangeCodes.PriceStarted, null)]
    [InlineData(ClinicChangeCodes.ContractOverlap, null)]
    [InlineData(ClinicChangeCodes.ContractOver, null)]
    [InlineData(ClinicChangeCodes.KeyReused, null)]
    public async Task ARefusal_IsA409_WithItsCodeAndNumber(string code, int? count)
    {
        await using var host = Host();
        changes.Answer = ClinicChangeResult.Conflict(code, count);

        var response = await SendAsync(host.CreateClient().SignedInAs(7, 1, Editor), "PUT", "/5/schedule");

        Assert.Equal((HttpStatusCode.Conflict, "application/problem+json"), (response.StatusCode, response.Content.Headers.ContentType!.MediaType));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, body.GetProperty("code").GetString());
        Assert.Equal(count, body.TryGetProperty("count", out var number) ? number.GetInt32() : null);
    }

    [Fact]
    public async Task ErrorsNameTheirField_AReplayIsMarked_AndAnUnknownClinicIsNotFound()
    {
        await using var host = Host();
        var client = host.CreateClient().SignedInAs(7, 1, Editor);

        var errors = new FieldErrors();
        errors.Add(ClinicFields.Hours, "Wrong");
        changes.Answer = ClinicChangeResult.Invalid(errors);
        var invalid = await SendAsync(client, "PUT", "/5/schedule");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("Wrong", (await invalid.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").GetProperty("hours")[0].GetString());

        changes.Answer = new(ClinicChangeOutcome.Replayed, new ClinicChangeView(5, 8, 4));
        Assert.Equal("true", (await SendAsync(client, "POST", "/5/contacts")).Headers.GetValues("Idempotent-Replayed").Single());

        changes.Answer = ClinicChangeResult.NotFound;
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(client, "PATCH", "/6")).StatusCode);
    }

    /// <summary>Remembers each call and gives the same answer to all.</summary>
    public class Changes : DispatchProxy
    {
        public List<(string Command, object?[] Arguments)> Calls { get; } = [];

        public ClinicChangeResult Answer { get; set; } = new(ClinicChangeOutcome.Done, new ClinicChangeView(5, 8, 4));

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Calls.Add((targetMethod!.Name, args!));
            return Task.FromResult(Answer);
        }
    }
}
