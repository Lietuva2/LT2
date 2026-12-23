using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Proposals;
using Lt2.Parliament.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Parliament.Application;

/// <summary>
/// <see cref="IProposalAiDescriptions"/> (design 8.33.3): the worker's own reading of a proposal, asked for by a moderator now
/// (<see cref="ProposalDescriber"/>), whether or not the Seimas has decided on it.
/// </summary>
internal sealed class ProposalAiDescriptions(ProposalDescriber describer, IDbContextFactory<ParliamentDb> contexts, ISettings settings) : IProposalAiDescriptions
{
    public async Task<Result<Unit>> DescribeAsync(Guid proposalId, StaffActor moderator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(moderator);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var item = await (from p in db.BillProposals.AsNoTracking()
                          join b in db.Bills.AsNoTracking() on p.BillId equals b.Id
                          where p.Id == proposalId && p.GoneAt == null
                          select new ProposalToRead(p.Id, b.Number, b.Title, p.Url)).FirstOrDefaultAsync(cancellationToken);
        if (item is null)
        {
            return Error.NotFound("proposal.not-found");
        }

        var perDay = await settings.GetAsync(SettingKeys.AiProposalsPerDay, cancellationToken);
        if (!describer.CanDescribe || perDay == 0)
        {
            return Error.Conflict("proposal-ai.off");
        }

        var tried = await describer.RunAsync(item, perDay, moderator, cancellationToken);
        return (tried.Refusal, tried.Outcome) switch
        {
            (null, ProposalAttemptOutcomes.Saved) => Result.Ok(),
            (ProposalAskRefusals.Limit, _) => new Error(ErrorKind.TooManyRequests, "proposal-ai.limit"),
            (ProposalAskRefusals.AskedToday, _) => Error.Conflict("proposal-ai.asked-today"),
            (ProposalAskRefusals.Described or ProposalAskRefusals.Moderated, _) => Error.Conflict("proposal-ai.described"),
            (_, ProposalAttemptOutcomes.NotFetched) => Error.Conflict("proposal-ai.not-fetched"),
            (_, ProposalAttemptOutcomes.NotEnough or ProposalAttemptOutcomes.NoText) => Error.Conflict("proposal-ai.not-enough"),
            (_, ProposalAttemptOutcomes.TooLong) => Error.Conflict("proposal-ai.too-long"),
            _ => Error.Conflict("proposal-ai.failed"),
        };
    }
}
