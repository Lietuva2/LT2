using Lt2.Appeals.Application;
using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.Parliament;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.DemoData;

/// <summary>
/// Part of <c>--demo-appeal</c> (design 8.33): invented short descriptions of the stand-in's invented proposals to bills, and
/// invented support for them, so the bill page's section, the line beside each side's number and the list of proposals can be
/// seen locally. The supporters are the accounts of <see cref="DemoAppeal.Bill"/>, with the sides they hold there.
/// </summary>
internal static class DemoProposals
{
    /// <summary>The proposals of the stand-in's <c>pasiulyti_ta.json</c>, by its row ids. A proposal decided or not imported is left out.</summary>
    private static readonly IReadOnlyList<Spec> Proposals =
    [
        new(2, "Mažesnis tarifas parduodant šeimos verslą", "Pajamoms už parduotą šeimos verslą liktų 20 % tarifas, jei verslas valdytas bent dešimt metų.", 500, 740),
        new(4, "Pataisa įsigaliotų metais vėliau", "Trečias tarifas būtų taikomas nuo 2028 m. sausio 1 d., o ne nuo 2027 m.", 640, 60),
        new(1, "Aukštesnė pajamų riba", "32 % tarifas būtų taikomas pajamoms, viršijančioms 72, o ne 60 vidutinių darbo užmokesčių.", 91, 4),
    ];

    private sealed record Spec(int Row, string Title, string Text, int FromFor, int FromAgainst)
    {
        public Guid Id => new($"00000000-0000-4000-8000-{Row:D12}");
    }

    /// <summary>Describes and supports the invented proposals still open; repeatable. Returns how many supports were written.</summary>
    public static async Task<int> SeedAsync(DemoModules modules, InventedRecordSpec people, StaffActor moderator, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = modules.Scope();
        await using var db = await InventedRecord.Context(scope, cancellationToken);
        var proposals = DemoModules.Get<IBillProposals>(scope);
        var written = 0;
        foreach (var spec in Proposals)
        {
            if (await proposals.FindAsync(spec.Id, cancellationToken) is not { Open: true } proposal)
            {
                continue;
            }

            if (!proposal.Described)
            {
                await DemoModules.Get<IProposalDescriptions>(scope).WriteAsync(spec.Id, spec.Title, spec.Text, moderator, cancellationToken);
            }

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var record = await DemoModules.Get<BillRecords>(scope).EnsureAsync(db, proposal.BillNumber, cancellationToken, forWrite: true);
            if (!record.IsSuccess || await db.ProposalSupports.AnyAsync(s => s.ProposalId == spec.Id, cancellationToken))
            {
                continue;
            }

            var supporters = Of(Sides.For, spec.FromFor).Concat(Of(Sides.Against, spec.FromAgainst)).ToList();
            db.ProposalSupports.AddRange(supporters.Select((user, i) =>
                new ProposalSupport { ProposalId = spec.Id, UserId = user, RecordId = record.Value.Id, CreatedAt = now.AddMinutes(-10 * (i + 1)) }));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            db.ChangeTracker.Clear();
            written += supporters.Count;
        }

        await NameAsync(db, now, cancellationToken);
        return written;

        IEnumerable<Guid> Of(string side, int count) => people.Positions.Where(p => p.Side == side).Select(p => p.UserId).Take(count);
    }

    /// <summary>
    /// Design 8.33.7: the first proposal is named by the invented argument about selling a family business and by two invented
    /// comments under the bill's first argument, the second proposal by a third comment there, which names both. Repeatable.
    /// </summary>
    private static async Task NameAsync(AppealsDb db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var (family, later) = (Proposals[0].Id, Proposals[1].Id);
        var reasons = await (from r in db.Reasons
                             join a in db.BillRecords on r.RecordId equals a.Id
                             where a.BillNumber == DemoAppeal.Bill && r.Status == ReasonStatuses.Published
                             orderby r.CreatedAt, r.Id
                             select r).ToListAsync(cancellationToken);
        if (reasons.Count == 0)
        {
            return;
        }

        if (reasons.Find(r => r.Text.Contains("šeimos verslo pardavimą", StringComparison.Ordinal)) is { } about)
        {
            about.ProposalIds = [family];
        }

        // Design 8.36: the second one puts its question to an MP as well, one of those who made the first proposal.
        const long jonasPetraitis = 99000001;
        var comments = new (int N, int Author, Guid[] About, string Text)[]
        {
            (1, 2, [family], "Su šiuo pakeitimu projektas būtų priimtinas: vienkartinis verslo pardavimas nėra nuolatinės pajamos."),
            (2, 3, [family], "Dešimties metų riba per griežta, daug įmonių gyvuoja trumpiau. Jonas Petraitis, gal pakaktų penkerių?"),
            (3, 1, [later, family], "Metai pasiruošti būtų naudingi ir buhalteriams, ir „Sodrai“. O kartu su lengvata šeimos verslui projektas būtų visai kitas."),
        };
        foreach (var (n, author, named, text) in comments)
        {
            var id = new Guid($"0193b000-0412-7000-b000-{n:D12}");
            if (!await db.Comments.AnyAsync(c => c.Id == id, cancellationToken))
            {
                db.Comments.Add(new Comment
                {
                    Id = id, TargetKind = CommentKinds.Reason, TargetId = reasons[0].Id, BillNumber = DemoAppeal.Bill, SpeaksAs = CommentVoices.Person,
                    AuthorUserId = DemoAppeal.OrganisationMember(author), Text = text, ProposalIds = named, MpIds = n == 2 ? [jonasPetraitis] : [], CreatedAt = now.AddHours(-20 + n),
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
