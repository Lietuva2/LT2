using Lt2.Appeals.Application;
using Lt2.Appeals.Domain;
using Lt2.Parliament;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Lt2.DemoData;

/// <summary>
/// <c>--demo-appeal</c>: fills the record of XVP-0412 with invented accounts, so the local bill page shows
/// numbers like a real one's: 6 800 ask to vote for (6 150 of them accounts older than 30 days),
/// 4 280 against (3 900), four arguments with their "Man svarbu" counts. It also gives <see cref="AiBill"/>
/// an invented description with the source <c>ai</c> (design 8.13), under the same refusals.
/// <para>
/// It refuses unless both hold: the configuration says <c>Demo:Allowed=true</c> (only <c>deploy/.env</c>, the local
/// defaults, sets it), and the parliament data is the stand-in's (<see cref="ParliamentMaintenance.IsDataInventedAsync"/>):
/// a database that ever imported from the real Seimas service can never be given invented participants. It writes through the
/// modules (<see cref="DemoModules"/>): no rule of theirs is copied here.
/// </para>
/// </summary>
public static class DemoAppeal
{
    public const string Bill = "XVP-0412";
    public const int For = 6800;
    public const int ForOlder = 6150;
    public const int Against = 4280;
    public const int AgainstOlder = 3900;

    public const string Description =
        "Įvedamas trečias pajamų mokesčio tarifas: metinėms pajamoms, viršijančioms 60 vidutinių darbo užmokesčių, būtų taikomas 32 % tarifas vietoj 20 %.\n" +
        "Dividendai ir pajamos iš akcijų pardavimo įskaičiuojamos į tą pačią ribą. Pataisa įsigaliotų 2027 m. sausio 1 d.";

    /// <summary>
    /// Design 8.13: a second bill gets an invented AI summary nobody has read (source <c>ai</c>), so the label "Sukurta DI ·
    /// žmonių neperžiūrėta", "Pranešti apie klaidą" and the moderator's confirm, correct and remove can be seen locally
    /// without a provider key. Invented text, not made by any AI.
    /// </summary>
    public const string AiBill = "XVP-0533";

    /// <summary>The invented readable title beside <see cref="AiDescription"/> (design 8.13.1): at most 90 characters, no full stop.</summary>
    public const string AiPlainTitle = "Savivaldybės galės pačios nustatyti vietinių rinkliavų dydį";

    public const string AiDescription =
        "Projektas leistų savivaldybėms pačioms nustatyti vietinių rinkliavų dydį pagal paslaugos sąnaudas, o ne pagal bendrą visai šaliai dydį. " +
        "Rinkliavų dydžius savivaldybės turėtų skelbti iki kitų metų pradžios. Pataisa įsigaliotų 2027 m. sausio 1 d.";

    /// <summary>
    /// What happened, for the console. <c>AiDescription</c>: <c>created</c>, <c>already there</c> or <c>left as it is</c>.
    /// <c>Organisations</c>: how many of the invented organisations on <see cref="Bill"/> were created (design 8.14.14).
    /// <c>ProposalSupports</c>: invented supports of the invented proposals to bills written now (design 8.33).
    /// <c>PositionConsentsGiven</c>: invented accounts made before the positions consent's newest text that gave it now (6.5).
    /// <c>Confirmed</c>: invented accounts counted among the confirmed persons now (6.6).
    /// </summary>
    public sealed record Outcome(string Status, int AccountsCreated, string AiDescription, int Organisations = 0, int TermsAccepted = 0, string ClosedBill = "left as it is", string ClosedBills = "", int PositionConsentsGiven = 0, int ProposalSupports = 0, int Confirmed = 0);

    public static async Task<Outcome> RunAsync(IConfiguration configuration, string connectionString, TimeProvider clock, CancellationToken cancellationToken)
    {
        await RefuseElsewhereAsync(configuration, connectionString, cancellationToken);
        await using var modules = DemoModules.Open(connectionString, clock);
        if (await ParliamentFacts.TitleAsync(modules, Bill, cancellationToken) is null)
        {
            throw new InvalidOperationException($"Refused: bill {Bill} is not in the parliament data yet; let the worker import from the stand-in first.");
        }

        if (await ParliamentFacts.TitleAsync(modules, AiBill, cancellationToken) is null)
        {
            throw new InvalidOperationException($"Refused: bill {AiBill} is not in the parliament data yet; let the worker import from the stand-in first.");
        }

        var now = modules.Clock.GetUtcNow();
        var people = Build(now);
        var created = await InventedMembers.CreateAsync(modules, people.Members, cancellationToken);

        // Design 8.22.2: accounts made by an earlier run, before the terms of use (or before their newest version), accept them
        // now, so re-running this command brings an existing local database up to date.
        var termsAccepted = await InventedMembers.AcceptTermsAsync(modules, people.Members, cancellationToken);

        // Design 6.5: likewise the positions consent's newest text (2026-12-27: it covers "Man svarbu", supported proposals and
        // the emails about them too), so the invented sides, marks and supports rest on the consent in force and the closed bills still find these accounts.
        var consentsGiven = await InventedMembers.GivePositionConsentAsync(modules, people.Members, cancellationToken);
        var outcome = await InventedRecord.SeedAsync(modules, people.Record, cancellationToken);
        if (outcome == InventedRecordOutcome.BillTaken)
        {
            throw new InvalidOperationException($"Refused: {Bill} already has a record that people took part on; the demonstration fills only a bill nobody took part in.");
        }

        // The invented AI summary links to the bill's own e-seimas address from the (invented) parliament data.
        var address = await ParliamentFacts.AddressAsync(modules, AiBill, cancellationToken);
        var summary = await InventedRecord.SeedAiDescriptionAsync(modules, AiBill, AiDescription, AiPlainTitle, address, ["savivaldybės", "rinkliavos"], now.AddDays(-2), cancellationToken);

        // Design 8.14.14: invented organisations with statements on the bill, so "Organizacijų pozicijos" can be seen. Their
        // representatives are invented accounts of their own, with no side on any bill.
        var organisations = Organisations();
        await InventedMembers.CreateAsync(modules, OrganisationMembers(now), cancellationToken);
        termsAccepted += await InventedMembers.AcceptTermsAsync(modules, OrganisationMembers(now), cancellationToken);
        consentsGiven += await InventedMembers.GivePositionConsentAsync(modules, OrganisationMembers(now), cancellationToken);
        var organisationsCreated = await InventedOrganisations.SeedAsync(modules, organisations, now, cancellationToken);

        // Design 8.23: invented comments and "Sutinku" under the first argument and the first statement, by the organisations'
        // invented representatives as persons, so "Komentarai" and its controls can be seen and walked before the islands start.
        await SeedCommentsAsync(modules, now, cancellationToken);

        // Design 8.33: invented descriptions of the stand-in's proposals to bills, and support for them.
        var supports = await DemoProposals.SeedAsync(modules, people.Record, new StaffActor(OrganisationMember(1), Roles.Moderator, null), now, cancellationToken);

        // Design 6.6: a share of the bill's invented people count as confirmed persons, so the numbers beside the totals can be seen.
        var confirmed = await DemoConfirmed.SeedAsync(modules, people.Record, cancellationToken);

        // Design 8.26.5: a bill the Seimas voted on finally, with invented positions, so the analytics page's comparison can be seen.
        var (closedBill, closedCreated, closedTerms, closedConsents) = await SeedClosedBillAsync(modules, cancellationToken);
        created += closedCreated;
        termsAccepted += closedTerms;
        consentsGiven += closedConsents;

        // Design 8.26.5: thirty more invented closed bills, sides only from the invented accounts made above.
        var closedBills = await DemoClosedBills.SeedAsync(modules, cancellationToken);
        return new Outcome(
            outcome == InventedRecordOutcome.Created ? "created" : "already there",
            created,
            summary switch
            {
                InventedRecordOutcome.Created => "created",
                InventedRecordOutcome.AlreadyThere => "already there",
                _ => "left as it is",
            },
            organisationsCreated,
            termsAccepted,
            closedBill,
            closedBills.ToString(),
            consentsGiven,
            supports,
            confirmed);
    }

    /// <summary>Throws unless the configuration allows the demonstration and the parliament data is the stand-in's.</summary>
    internal static async Task RefuseElsewhereAsync(IConfiguration configuration, string connectionString, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!configuration.GetValue<bool>("Demo:Allowed"))
        {
            throw new InvalidOperationException("Refused: --demo-appeal runs only where Demo:Allowed is true (the local stack's deploy/.env).");
        }

        if (!await ParliamentMaintenance.IsDataInventedAsync(connectionString, cancellationToken))
        {
            throw new InvalidOperationException("Refused: --demo-appeal needs the Seimas stand-in's invented parliament data, and this database holds none or real data.");
        }
    }

    /// <summary>Two comments under the bill's first published argument and one under its first statement, with "Sutinku"; repeatable.</summary>
    private static async Task SeedCommentsAsync(DemoModules modules, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = modules.Scope();
        await using var db = await InventedRecord.Context(scope, cancellationToken);
        var record = await AppealReads.FindRecordAsync(db, Bill, tracking: false, cancellationToken);
        var reason = record is null
            ? null
            : await db.Reasons.AsNoTracking().Where(r => r.RecordId == record.Id && r.Status == ReasonStatuses.Published)
                .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(cancellationToken);
        var statement = await db.OrganisationStatements.AsNoTracking().Where(s => s.BillNumber == Bill && s.Status == StatementStatuses.Published)
            .OrderBy(s => s.Id).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(cancellationToken);
        var comments = new (Guid Id, string Kind, Guid? Target, Guid Author, string Text, DateTimeOffset At)[]
        {
            (Comment(1), CommentKinds.Reason, reason, OrganisationMember(1), "Ar skaičiuota, kiek tai kainuotų savivaldybėms? Būtų gerai matyti šaltinį.", now.AddDays(-3)),
            (Comment(2), CommentKinds.Reason, reason, OrganisationMember(2), "Šaltinis: https://pavyzdys.test/tyrimas (išgalvotas).", now.AddDays(-2)),
            (Comment(3), CommentKinds.Statement, statement, OrganisationMember(3), "Ar asociacija skaičiavo poveikį mažoms įmonėms?", now.AddDays(-1)),
        };
        var ids = comments.Select(c => c.Id).ToList();
        var there = (await db.Comments.AsNoTracking().Where(c => ids.Contains(c.Id)).Select(c => c.Id).ToListAsync(cancellationToken)).ToHashSet();
        foreach (var c in comments.Where(c => c.Target is not null && !there.Contains(c.Id)))
        {
            db.Comments.Add(new Lt2.Appeals.Domain.Comment
            {
                Id = c.Id,
                TargetKind = c.Kind,
                TargetId = c.Target!.Value,
                BillNumber = Bill,
                SpeaksAs = CommentVoices.Person,
                AuthorUserId = c.Author,
                Text = c.Text,
                Status = CommentStatuses.Published,
                CreatedAt = c.At,
            });
            there.Add(c.Id);
        }

        await db.SaveChangesAsync(cancellationToken);
        var agreements = new[] { (Comment(1), OrganisationMember(2)), (Comment(1), OrganisationMember(3)), (Comment(2), OrganisationMember(1)) };
        var given = (await db.CommentAgreements.AsNoTracking().Where(a => ids.Contains(a.CommentId)).Select(a => new { a.CommentId, a.UserId }).ToListAsync(cancellationToken))
            .Select(a => (a.CommentId, a.UserId)).ToHashSet();
        db.CommentAgreements.AddRange(agreements.Where(a => there.Contains(a.Item1) && !given.Contains(a))
            .Select(a => new CommentAgreement { CommentId = a.Item1, UserId = a.Item2, CreatedAt = now.AddHours(-12) }));
        await db.SaveChangesAsync(cancellationToken);

        static Guid Comment(int n) => new($"0193b000-0412-7000-a000-{n:D12}");
    }

    /// <summary>The invented organisations' representatives: accounts of their own, never given a side.</summary>
    public static IReadOnlyList<InventedMember> OrganisationMembers(DateTimeOffset now) =>
    [
        new(OrganisationMember(1), $"demo.org1@{InventedMembers.Domain}", "Laura P.", now.AddDays(-200)),
        new(OrganisationMember(2), $"demo.org2@{InventedMembers.Domain}", "Tomas V.", now.AddDays(-150)),
        new(OrganisationMember(3), $"demo.org3@{InventedMembers.Domain}", "Eglė S.", now.AddDays(-120)),
    ];

    internal static Guid OrganisationMember(int n) => new($"0193b000-0412-7000-9000-{n:D12}");

    /// <summary>
    /// Three invented organisations on <see cref="Bill"/> (design 8.14.14): one confirmed by an invented domain asking to
    /// vote for, with a goal; one unconfirmed asking to vote against; one confirmed by a moderator with remarks. Names that
    /// say they are examples, on the reserved <c>pavyzdys.test</c> domain.
    /// </summary>
    public static IReadOnlyList<InventedOrganisationSpec> Organisations() =>
    [
        new(
            "pavyzdine-mokesciu-aiskumo-asociacija",
            "Pavyzdinė mokesčių aiškumo asociacija",
            "Išgalvota organizacija demonstraciniams duomenims: aiškina, kaip mokesčiai paliečia skirtingas pajamų grupes.",
            "https://mokesciai.pavyzdys.test",
            ConfirmationKinds.Domain,
            OrganisationMember(1),
            new InventedStatement(
                Bill,
                StatementStances.For,
                "Prašome balsuoti už. Trečias tarifas didžiausioms pajamoms sumažintų skirtumą tarp to, kiek nuo pajamų sumoka samdomi darbuotojai ir didžiausias pajamas gaunantys žmonės.\nSiūlome kartu įvertinti, kaip pataisa paveiks savivaldybių biudžetus.",
                "https://mokesciai.pavyzdys.test/pozicija",
                8000)),
        new(
            "pavyzdinis-seimos-verslu-samburis",
            "Pavyzdinis šeimos verslų sambūris",
            "Išgalvota organizacija demonstraciniams duomenims: smulkiųjų šeimos įmonių savininkai.",
            "https://seimos-verslai.pavyzdys.test",
            null,
            OrganisationMember(2),
            new InventedStatement(
                Bill,
                StatementStances.Against,
                "Prašome balsuoti prieš. Akcijų pardavimo įskaičiavimas į tą pačią ribą paliestų vienkartinius įvykius, pavyzdžiui, šeimos verslo pardavimą išeinant į pensiją.",
                null,
                null)),
        new(
            "pavyzdine-viesuju-finansu-stebesena",
            "Pavyzdinė viešųjų finansų stebėsena",
            "Išgalvota organizacija demonstraciniams duomenims: stebi, kaip rengiami biudžeto pakeitimai.",
            null,
            ConfirmationKinds.Moderator,
            OrganisationMember(3),
            new InventedStatement(
                Bill,
                StatementStances.Remarks,
                "Pastabos: aiškinamajame rašte nenurodyta, kiek žmonių paliestų naujas tarifas. Prašome šį skaičių paskelbti prieš svarstymą.",
                "https://finansai.pavyzdys.test/pastabos",
                null)),
    ];

    /// <summary>The invented people and the record, the same on every run (fixed seed and identifiers).</summary>
    public static (IReadOnlyList<InventedMember> Members, InventedRecordSpec Record) Build(DateTimeOffset now)
    {
        var random = new Random(412);
        var members = new List<InventedMember>();
        var positions = new List<InventedPosition>();

        Guid Id(int n) => new($"0193b000-0412-7000-8000-{n:D12}");
        DateTimeOffset Older() => now.AddDays(-random.Next(31, 420)).AddMinutes(-random.Next(0, 1440));
        DateTimeOffset Newer() => now.AddDays(-random.Next(1, 29)).AddMinutes(-random.Next(0, 1440));

        void Add(int n, string side, bool older, string? name = null)
        {
            var since = older ? Older() : Newer();
            members.Add(new InventedMember(Id(n), $"demo.{n:D5}@{InventedMembers.Domain}", name, since));

            // Sides taken at any time since the record opened (not all on day one), so the invented data does not read as
            // a surge of new accounts.
            var opened = now.AddDays(-75);
            var earliest = since > opened ? since : opened;
            var taken = earliest + TimeSpan.FromMinutes(random.NextDouble() * (now - earliest).TotalMinutes);
            positions.Add(new InventedPosition(Id(n), side, since, taken));
        }

        // The named authors (design 8.12: nobody opened anything; the description is a moderator's).
        Add(1, Sides.Against, true, "Rūta Mockutė");
        Add(2, Sides.For, true, "Giedrė L.");
        Add(3, Sides.For, true, "Mindaugas R.");
        Add(4, Sides.Against, true, "Aistė Kazlaitė");

        var n = 5;
        for (var i = 2; i < For; i++)
        {
            Add(n++, Sides.For, i < ForOlder);
        }

        for (var i = 2; i < Against; i++)
        {
            Add(n++, Sides.Against, i < AgainstOlder);
        }

        var forIds = positions.Where(p => p.Side == Sides.For).Select(p => p.UserId).ToList();
        var againstIds = positions.Where(p => p.Side == Sides.Against).Select(p => p.UserId).ToList();
        // Nobody marks their own argument (owner, 2026-11-17): each author is left out of their own argument's marks.
        var reasons = new List<InventedReason>
        {
            new(Id(2), Sides.For, "Didžiausias pajamas gaunantys dabar moka mažesnį efektyvųjį tarifą nei samdomi darbuotojai.", forIds.Where(u => u != Id(2)).Take(1920).ToList()),
            new(Id(3), Sides.For, "Gynyba finansuojama nekeliant PVM.", forIds.Where(u => u != Id(3)).Skip(1000).Take(1310).ToList()),
            new(Id(1), Sides.Against, "Akcijų pardavimo įskaičiavimas paliečia vienkartinius įvykius, pvz., šeimos verslo pardavimą.", againstIds.Where(u => u != Id(1)).Take(1480).ToList()),
            new(Id(4), Sides.Against, "Skatina įmonių steigėjus keisti mokestinę rezidavimo vietą.", againstIds.Where(u => u != Id(4)).Skip(800).Take(970).ToList()),
        };

        var opened = now.AddDays(-75);
        return (members, new InventedRecordSpec(Bill, Description, opened, positions, reasons)
        {
            BroadInterestReason = "Keistųsi mokestis, kurį moka dauguma dirbančių gyventojų.",
            Tags = ["mokesčiai", "gyventojų_pajamų_mokestis"],
        });
    }

    /// <summary>
    /// Design 8.26.5: the stand-in's local overlay holds <see cref="ClosedBill"/> with an adoption vote nine days ago (with
    /// per-MP ballots); this gives it a record with invented positions taken before the vote and closes it as the closing job
    /// would, so the dot plot, its table and a member's comparison can be seen on the local stack. Positions only: the
    /// example numbers of <see cref="Bill"/> stay as they are.
    /// </summary>
    public const string ClosedBill = "XVP-0707";
    public const int ClosedFor = 1240;
    public const int ClosedForOlder = 1100;
    public const int ClosedAgainst = 860;
    public const int ClosedAgainstOlder = 760;

    public const string ClosedDescription =
        "Viešųjų pirkimų sutartys ir jų pakeitimai būtų skelbiami per tris darbo dienas nuo pasirašymo, o mažos vertės pirkimų riba pakelta iki 15 000 eurų.";

    /// <summary>Seeds and closes <see cref="ClosedBill"/>; "not imported yet" while the stand-in's vote is not in the data.</summary>
    private static async Task<(string Status, int Created, int TermsAccepted, int ConsentsGiven)> SeedClosedBillAsync(DemoModules modules, CancellationToken cancellationToken)
    {
        if (await ParliamentFacts.FinalVoteAsync(modules, ClosedBill, cancellationToken) is not { } vote)
        {
            return ("not imported yet", 0, 0, 0);
        }

        var (members, record) = BuildClosed(vote.HeldAt);
        var created = await InventedMembers.CreateAsync(modules, members, cancellationToken);
        var terms = await InventedMembers.AcceptTermsAsync(modules, members, cancellationToken);
        var consents = await InventedMembers.GivePositionConsentAsync(modules, members, cancellationToken);
        var seeded = await InventedRecord.SeedAsync(modules, record, cancellationToken);
        if (seeded == InventedRecordOutcome.BillTaken)
        {
            return ("left as it is", created, terms, consents);
        }

        var closed = await InventedRecord.CloseAsync(modules, ClosedBill, vote.VoteId, vote.HeldAt.AddHours(1), cancellationToken);
        return (closed ? "created and closed" : "already there", created, terms, consents);
    }

    /// <summary>The invented people and the record of <see cref="ClosedBill"/>, the same on every run (fixed seed and identifiers).</summary>
    public static (IReadOnlyList<InventedMember> Members, InventedRecordSpec Record) BuildClosed(DateTimeOffset votedAt)
    {
        var random = new Random(707);
        var members = new List<InventedMember>();
        var positions = new List<InventedPosition>();
        var opened = votedAt.AddDays(-50);

        Guid Id(int n) => new($"0193b000-0707-7000-8000-{n:D12}");

        void Add(int n, string side, bool older, string? name = null)
        {
            var since = older ? votedAt.AddDays(-random.Next(31, 420)) : votedAt.AddDays(-random.Next(1, 29)).AddMinutes(-random.Next(0, 1440));
            members.Add(new InventedMember(Id(n), $"demo.closed.{n:D5}@{InventedMembers.Domain}", name, since));
            var earliest = since > opened ? since : opened;
            var latest = votedAt.AddHours(-2);
            var taken = earliest + TimeSpan.FromMinutes(random.NextDouble() * Math.Max(1, (latest - earliest).TotalMinutes));
            positions.Add(new InventedPosition(Id(n), side, since, taken));
        }

        Add(1, Sides.For, true, "Saulius K.");
        Add(2, Sides.Against, true, "Ieva D.");
        var n = 3;
        for (var i = 1; i < ClosedFor; i++)
        {
            Add(n++, Sides.For, i < ClosedForOlder);
        }

        for (var i = 1; i < ClosedAgainst; i++)
        {
            Add(n++, Sides.Against, i < ClosedAgainstOlder);
        }

        var forIds = positions.Where(p => p.Side == Sides.For).Select(p => p.UserId).ToList();
        var againstIds = positions.Where(p => p.Side == Sides.Against).Select(p => p.UserId).ToList();
        var reasons = new List<InventedReason>
        {
            new(Id(1), Sides.For, "Greitai paskelbtos sutartys leidžia laiku pastebėti neįprastus pakeitimus.", forIds.Where(u => u != Id(1)).Take(410).ToList()),
            new(Id(2), Sides.Against, "Pakelta mažos vertės pirkimų riba sumažintų konkurenciją mažuose pirkimuose.", againstIds.Where(u => u != Id(2)).Take(290).ToList()),
        };
        return (members, new InventedRecordSpec(ClosedBill, ClosedDescription, opened, positions, reasons));
    }
}