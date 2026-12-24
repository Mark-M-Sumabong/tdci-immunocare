using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Moves an appointment as an approved reschedule request does, without the request and its approval (those are
/// RequestRescheduleTests'): for tests about what a move leaves behind.
/// </summary>
internal static class AppointmentMoves
{
    public static async Task MoveAppointmentAsync(
        this IServiceProvider provider, int requestId, int clinicId, DateOnly date, string time, int by, Guid? key = null, string? note = null, int max = 3)
    {
        var store = provider.GetRequiredService<IRequestRescheduleStore>();
        await using var transaction = await provider.GetRequiredService<ImmunoCareDbContext>().Database.BeginTransactionAsync();
        var request = (await store.FindAsync(requestId, CancellationToken.None))!;
        var (held, start, zone, at) = (request.Held!, TimeOnly.Parse(time), "Asia/Manila", TimeProvider.System.GetUtcNow());
        await store.ApplyAsync(
            requestId,
            new ScheduleChangeDetails(clinicId, date, start, zone, "crew-unavailable", note, by, at, key ?? Guid.NewGuid()),
            max,
            new MedicalRequestRescheduledEvent(
                requestId, request.Slot.ClientId, request.Slot.CrewMemberId, held.ClinicId, held.Date, held.StartTime, clinicId, date, start, zone,
                "crew-unavailable", by, at).ToOutbox(),
            CancellationToken.None);
        await transaction.CommitAsync();
    }
}
