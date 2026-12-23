using Lt2.Parliament.Import.Conclusions;
using Lt2.Parliament.Import.Parsing;
using Lt2.SharedKernel;

namespace Lt2.Parliament.Application;

/// <summary><see cref="IBillConclusions"/> (design 8.33.3): the worker's own look-up of one bill, asked for by a moderator now (<see cref="ConclusionReader"/>).</summary>
internal sealed class BillConclusions(ConclusionReader reader, IAuditLog audit) : IBillConclusions
{
    public async Task<Result<BillConclusionsFound>> LookUpAsync(string billNumber, StaffActor moderator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(moderator);
        if (!reader.CanRead)
        {
            return Error.Conflict("conclusions.off");
        }

        var number = BillNumbers.First((billNumber ?? "").Trim());
        if (number is null)
        {
            return Error.NotFound("bill.not-found");
        }

        // Audited before anything changes: what is found and read is saved piece by piece, and the moderator may leave meanwhile.
        var looked = await reader.LookUpAsync(
            number,
            token => audit.WriteAsync(
                new AuditEntry("moderation.conclusions.look-up", moderator.UserId, moderator.Role, "bill:" + number, IpHash: moderator.IpHash),
                cancellationToken: token),
            cancellationToken);
        if (looked.Refusal is ConclusionLookupRefusals.NoBill)
        {
            return Error.NotFound("bill.not-found");
        }

        if (looked.Refusal is ConclusionLookupRefusals.Busy)
        {
            return Error.Conflict("conclusions.busy");
        }

        return looked.Refusal is null ? new BillConclusionsFound(looked.Found, looked.Read) : Error.Conflict("conclusions.not-fetched");
    }
}
