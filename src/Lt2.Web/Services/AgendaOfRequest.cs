using System.Data.Common;
using Lt2.SharedKernel;

namespace Lt2.Web.Services;

/// <summary>
/// The bills' planned dates (<see cref="IPlannedAgenda.DaysForBillsAsync"/>, Parliament) as one request reads them, shared per bill
/// as <see cref="CatalogueOfRequest"/> shares the catalogue: the bill's page, its record and the summaries' lines each ask.
/// The window and a moderator's correction are passed through.
/// </summary>
internal sealed class AgendaOfRequest(IPlannedAgenda agenda, IHttpContextAccessor accessor) : IPlannedAgenda
{
    private readonly KeyedReads<IReadOnlyList<PlannedDate>> days = new(accessor);

    /// <summary>Registers the decorator over the planned agenda the Parliament module registered.</summary>
    public static void Register(IServiceCollection services) =>
        KeyedReads.Decorate<IPlannedAgenda>(services, (provider, inner) => new AgendaOfRequest(inner, provider.GetRequiredService<IHttpContextAccessor>()));

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<PlannedDate>>> DaysForBillsAsync(IReadOnlyCollection<string> numbers, CancellationToken cancellationToken) =>
        days.Shares
            ? await days.ManyAsync(numbers, (missing, ct) => agenda.DaysForBillsAsync(missing, ct), cancellationToken)
            : await agenda.DaysForBillsAsync(numbers, cancellationToken);

    public Task<IReadOnlyList<PlannedDate>> BetweenAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        agenda.BetweenAsync(from, to, cancellationToken);

    public Task<IReadOnlyDictionary<DateOnly, string>> DayDocumentsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        agenda.DayDocumentsAsync(from, to, cancellationToken);

    public Task<IReadOnlyList<ApprovedDayChanges>> ApprovedChangesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        agenda.ApprovedChangesAsync(from, to, cancellationToken);

    public Task CorrectAsync(string number, DateOnly date, string? stage, Guid moderatorUserId, string note, DbTransaction transaction, CancellationToken cancellationToken) =>
        agenda.CorrectAsync(number, date, stage, moderatorUserId, note, transaction, cancellationToken);
}
