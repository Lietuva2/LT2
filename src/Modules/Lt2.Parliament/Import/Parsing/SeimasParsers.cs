using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Lt2.Parliament.Domain;

namespace Lt2.Parliament.Import.Parsing;

/// <summary>
/// Element and attribute names of the open-data responses. Each one is a line of the register of assumptions
/// (tests/Lt2.Parliament.ImportTests/Seimas/ASSUMPTIONS.md), marked there as seen in a live response or assumed.
/// </summary>
internal static class N
{
    // Terms
    public const string Term = "SeimoKadencija";
    public const string TermId = "kadencijos_id";
    public const string Name = "pavadinimas";
    public const string From = "data_nuo";
    public const string To = "data_iki";

    // MPs
    public const string Member = "SeimoNarys";
    public const string PersonId = "asmens_id";
    public const string FirstName = "vardas";
    public const string LastName = "pavardė";
    public const string Gender = "lytis";
    public const string NominatingParty = "iškėlusi_partija";
    public const string ElectedHow = "išrinkimo_būdas";
    public const string TermsServed = "kadencijų_skaičius";
    public const string Membership = "Pareigos";
    public const string BodyId = "padalinio_id";
    public const string BodyName = "padalinio_pavadinimas";
    public const string GroupId = "parlamentinės_grupės_id";
    public const string GroupName = "parlamentinės_grupės_pavadinimas";
    public const string Role = "pareigos";
    public const string Contact = "Kontaktai";
    public const string ContactKind = "rūšis";
    public const string ContactValue = "reikšmė";

    // Sessions and sittings
    public const string Session = "SeimoSesija";
    public const string SessionId = "sesijos_id";
    public const string Sitting = "SeimoPosėdis";
    public const string SittingId = "posėdžio_id";
    public const string Number = "numeris";
    public const string SittingKind = "tipas";
    public const string Starts = "pradžia";
    public const string Ends = "pabaiga";
    public const string Stenogram = "Stenograma";
    public const string StenogramLink = "stenogramos_nuoroda";

    // Agenda and proceedings
    public const string AgendaItem = "DarbotvarkėsKlausimas";
    public const string AgendaItemId = "darbotvarkės_klausimo_id";
    public const string AgendaStage = "KlausimoStadija";
    public const string AgendaDocumentLink = "dokumento_nuoroda";
    public const string PlannedFrom = "laikas_nuo";
    public const string PlannedTo = "laikas_iki";
    public const string Discussion = "darbotvarkes-klausimas";
    public const string DiscussionId = "svarst_kl_stad_id";
    public const string DiscussionAgendaId = "kl_stad_id";
    public const string DiscussionGroupId = "kl_gr_id";
    public const string DiscussionNumber = "nr";
    public const string Stage = "stadija";
    public const string Vote = "balsavimas";
    public const string ProceedingsVoteId = "bals_id";
    public const string ProceedingsVoteTime = "nuo";
    public const string Wording = "aprasas";
    public const string VoteHeading = "antraste";
    public const string ResultVote = "SeimoNariųBalsavimas";
    public const string VoteId = "balsavimo_id";
    public const string VoteTime = "balsavimo_laikas";
    public const string Speeches = "kalbos";
    public const string Speech = "kalbetojas";
    public const string SpeechId = "klb_id";
    public const string SpeakerPersonId = "asm_id";
    public const string SpeakerName = "asmuo";
    public const string SpeakerRole = "pareigos";
    public const string SpeechFrom = "nuo";
    public const string SpeechTo = "iki";

    // Vote results
    public const string Totals = "BendriBalsavimoRezultatai";
    public const string Seats = "viso";
    public const string Voted = "balsavo";
    public const string For = "už";
    public const string Against = "prieš";
    public const string Abstain = "susilaikė";
    public const string Note = "komentaras";
    public const string Ballot = "IndividualusBalsavimoRezultatas";
    public const string Faction = "frakcija";
    public const string Choice = "kaip_balsavo";

    // TAIS projects (p2b.tais_docs)
    public const string Project = "Document";
    public const string ProjectNumber = "projectRegistrationNo";
    public const string ProjectTitle = "title";
    public const string ProjectUrl = "url";
    public const string PreparedBy = "preparedBy";
    public const string PreparedByName = "name";
    public const string StatusChronology = "statusChronology";
    public const string ChronologyEntry = "entry";
    public const string ChronologyFrom = "dateFrom";
    public const string ChronologyEvent = "operation";
    public const string ChronologyEventName = "clsValue";
    public const string ChronologyNote = "notes";
    public const string RelatedDoc = "relatedDoc";
    public const string RelatedSort = "sort";
    public const string RelatedNumber = "registrationNo";
    public const string RelatedKind = "itemType";
    public const string RelatedId = "oid";

    // p2b.ad_seimo_kk_posedziai and p2b.ad_seimo_kk_pos_darb (design 8.32.1, 8.32.2)
    public const string InformationRoot = "SeimoInformacija";
    public const string Unit = "SeimoPadalinys";
    public const string CommitteeSitting = "SeimoKomitetoArKomisijosPosėdis";
    public const string SittingTime = "laikas";
    public const string SittingRoom = "patalpa";
    public const string SittingPlace = "vieta";
    public const string CommitteeAgenda = "SeimoKomitetoArKomisijosPosėdžioDarbotvarkė";
    public const string CommitteeAgendaItem = "SeimoKomitetoArKomisijosPosėdžioDarbotvarkėsKlausimas";
    public const string ItemNumber = "eil_nr";
    public const string CommitteeProjectNumber = "projekto_nr";
    public const string ItemStage = "stadija";
    public const string MainCommittee = "ar_pagrindinis";
    public const string MainCommitteeValue = "Pagrindinis";
}

/// <summary>
/// Thin parsers: one per service, from the raw body to records, no database and no rules beyond reading. Their shapes
/// are the part most likely to change once live responses are seen, so they stay apart from the import logic.
/// </summary>
internal static partial class SeimasParsers
{
    // These IDs come from separate Seimas sequences. Keep them separate from agenda and body IDs locally.
    private const long DiscussionIdOffset = long.MinValue / 2;
    private const long GroupIdOffset = long.MinValue / 2;
    private const string DistrictEnding = " apygardoje";

    /// <summary>
    /// A title's "(Nr. …)" part, found right to left: one or more registration numbers, each perhaps with a revision "(2)" and
    /// letters such as "GR", separated by commas or "ir".
    /// </summary>
    [GeneratedRegex(@"\(Nr\.\s*(?<numbers>[^()]*(?:\(\d+\)[^()]*)*)\)", RegexOptions.CultureInvariant | RegexOptions.RightToLeft)]
    private static partial Regex BillNumbersPart();

    public static IReadOnlyList<ParsedTerm> Terms(byte[] body) =>
        XmlRead.Load(body).All(N.Term)
            .Select(e => new ParsedTerm(checked((int)e.RequiredId(N.TermId)), e.Required(N.Name), e.RequiredDate(N.From), e.OptionalDate(N.To)))
            .ToList();

    public static IReadOnlyList<ParsedMember> Members(byte[] body) =>
        XmlRead.Load(body).All(N.Member).Select(Member).ToList();

    private static ParsedMember Member(XElement e)
    {
        var elected = e.Optional(N.ElectedHow);
        var district = elected?.EndsWith(DistrictEnding, StringComparison.Ordinal) == true
            ? elected[..^DistrictEnding.Length] : null;
        return new(
            e.RequiredId(N.PersonId),
            e.Required(N.FirstName),
            e.Required(N.LastName),
            e.Optional(N.Gender),
            e.RequiredDate(N.From),
            e.OptionalDate(N.To),
            e.Optional(N.NominatingParty),
            district is null ? elected : null,
            district,
            e.OptionalCount(N.TermsServed),
            e.Children(N.Membership)
                .Select(Membership).OfType<ParsedMembership>()
                .ToList(),
            e.Children(N.Contact)
                .Select(c => (Kind: c.Optional(N.ContactKind), Value: c.Optional(N.ContactValue)))
                .Where(c => c.Kind is not null && c.Value is not null)
                .Select(c => new ParsedContact(c.Kind!, c.Value!))
                .ToList());
    }

    private static ParsedMembership? Membership(XElement e)
    {
        var bodyId = e.OptionalId(N.BodyId);
        var groupId = e.OptionalId(N.GroupId);
        var bodyName = e.Optional(N.BodyName);
        var groupName = e.Optional(N.GroupName);
        var name = bodyId.HasValue ? bodyName : groupName;
        var id = bodyId ?? checked(GroupIdOffset + groupId);
        return id is { } key && name is not null
            ? new ParsedMembership(key, name, bodyId.HasValue ? VoteRules.Body(name) : BodyKind.Group,
                e.Optional(N.Role) ?? "", e.RequiredDate(N.From), e.OptionalDate(N.To))
            : null;
    }

    public static IReadOnlyList<ParsedSession> Sessions(byte[] body) =>
        XmlRead.Load(body).All(N.Session)
            .Select(e => new ParsedSession(e.RequiredId(N.SessionId), e.Required(N.Name), e.RequiredDate(N.From), e.OptionalDate(N.To)))
            .ToList();

    /// <summary>
    /// Every sitting of the session, also those the Seimas has not started: they are listed with an empty <c>pradžia</c>
    /// (register P7) and dated from their agenda (<see cref="AgendaTimes"/>, design 7.2).
    /// </summary>
    /// <summary>
    /// The committees' and commissions' sittings (design 8.32.1), each under its term and unit (the body's <c>padalinio_id</c>):
    /// identifier, title, start, room and place. A sitting without a title or a start is passed over. An answer without the
    /// list's root element is a format error: the import takes a sitting ahead missing from the list as gone, so only a
    /// well-formed answer of the right kind may be empty.
    /// </summary>
    public static IReadOnlyList<ParsedCommitteeSitting> CommitteeSittings(byte[] body)
    {
        var document = XmlRead.Load(body);
        document.RequiredRoot(N.InformationRoot);
        return document.All(N.CommitteeSitting)
            .Select(e => (Element: e, Title: e.Optional(N.Name), Starts: e.OptionalTime(N.SittingTime)))
            .Where(e => e.Title is not null && e.Starts is not null)
            .Select(e =>
            {
                var unit = e.Element.Enclosing(N.Unit) ?? throw new SeimasFormatException($"<{N.CommitteeSitting}> is not inside a <{N.Unit}>.");
                var term = e.Element.Enclosing(N.Term) ?? throw new SeimasFormatException($"<{N.CommitteeSitting}> is not inside a <{N.Term}>.");
                return new ParsedCommitteeSitting(
                    e.Element.RequiredId(N.SittingId), (int)term.RequiredId(N.TermId), unit.RequiredId(N.BodyId), e.Title!, e.Starts!.Value,
                    e.Element.Optional(N.SittingRoom), e.Element.Optional(N.SittingPlace));
            })
            .ToList();
    }

    /// <summary>
    /// A committee sitting's agenda (design 8.32.2): the sitting's identifier and each item with a number and a title. The
    /// staff named under an item (<c>KlausimoIšvadųRengėjai</c>, <c>KlausimoKuratoriai</c>) are never read. An answer without
    /// the list's root element is a format error; an agenda with no item (not drawn up yet), or an answer of the right kind
    /// without the agenda's element, is an empty list (the latter with no sitting).
    /// </summary>
    public static ParsedCommitteeAgenda CommitteeAgenda(byte[] body)
    {
        var document = XmlRead.Load(body);
        document.RequiredRoot(N.InformationRoot);
        if (document.All(N.CommitteeAgenda).FirstOrDefault() is not { } agenda)
        {
            return new ParsedCommitteeAgenda(null, []);
        }

        var items = agenda.Children(N.CommitteeAgendaItem)
            .Select(e => (Element: e, Position: e.OptionalId(N.ItemNumber), Title: e.Optional(N.Name)))
            .Where(e => e.Position is not null && e.Title is not null)
            .Select(e => new ParsedCommitteeAgendaItem(
                (int)e.Position!.Value, e.Element.Optional(N.CommitteeProjectNumber), e.Title!, e.Element.Optional(N.ItemStage),
                string.Equals(e.Element.Optional(N.MainCommittee), N.MainCommitteeValue, StringComparison.OrdinalIgnoreCase),
                e.Element.OptionalTime(N.PlannedTo)))
            .ToList();
        return new ParsedCommitteeAgenda(agenda.RequiredId(N.SittingId), items);
    }

    public static IReadOnlyList<ParsedSitting> Sittings(byte[] body) =>
        XmlRead.Load(body).All(N.Sitting)
            .Select(e => new ParsedSitting(e.RequiredId(N.SittingId), e.Optional(N.Number), e.Optional(N.SittingKind),
                e.OptionalTime(N.Starts), e.OptionalTime(N.Ends),
                e.Children(N.Stenogram).Select(s => HttpsLink(s.Optional(N.StenogramLink))).FirstOrDefault(l => l is not null)))
            .ToList();

    /// <summary>
    /// The planned time of the sitting an agenda is for: its <c>SeimoPosėdis</c> carries <c>laikas_nuo</c> and
    /// <c>laikas_iki</c> before the sitting starts (register A8, A9). Both null when the answer has no sitting or no times.
    /// </summary>
    public static ParsedPlannedTimes AgendaTimes(byte[] body) =>
        XmlRead.Load(body).All(N.Sitting).FirstOrDefault() is { } sitting
            ? new ParsedPlannedTimes(sitting.OptionalTime(N.PlannedFrom), sitting.OptionalTime(N.PlannedTo))
            : new ParsedPlannedTimes(null, null);

    public static IReadOnlyList<ParsedAgendaItem> Agenda(byte[] body) =>
        XmlRead.Load(body).All(N.AgendaItem)
            .SelectMany(e =>
            {
                var (title, number) = BillInTitle(e.Optional(N.Name) ?? "");
                return e.Children(N.AgendaStage).Select(stage => new ParsedAgendaItem(
                    stage.RequiredId(N.AgendaItemId), e.Optional(N.Number), title, stage.Optional(N.Name),
                    number, stage.Optional(N.AgendaDocumentLink)));
            })
            .ToList();

    /// <summary>
    /// The sitting as it happened, including votes on items absent from its published agenda. A vote on a group of items
    /// ("Klausimų grupė") is listed under the group's own discussion, which has a <c>kl_gr_id</c> but no <c>kl_stad_id</c> and
    /// no bill, and whose <c>nr</c> lists its items' agenda numbers ("1 -  5. 1, 1 -  5. 2"); an item of the group can also
    /// stand on its own, with the same <c>kl_gr_id</c>, with or without the vote. The vote keeps its group, so the import puts
    /// it on every bill of the group (design 7.2).
    /// </summary>
    public static ParsedProceedings Proceedings(byte[] body)
    {
        var document = XmlRead.Load(body);
        var items = new Dictionary<long, ParsedAgendaItem>();
        var votes = new Dictionary<long, (ParsedVoteReference Vote, bool Linked)>();
        foreach (var e in document.All(N.Vote))
        {
            var discussion = e.Enclosing(N.Discussion) ?? throw new SeimasFormatException($"<{N.Vote}> is not inside a <{N.Discussion}>.");
            var (itemId, agendaId, groupId, item) = Discussion(discussion);
            items.TryAdd(itemId, item);

            var voteId = e.RequiredId(N.ProceedingsVoteId);
            var wording = e.TextOf(N.Wording) ?? "";
            var consensus = VoteRules.IsConsensus(e.TextOf(N.VoteHeading), wording);
            var vote = new ParsedVoteReference(voteId, itemId, e.RequiredTimeOf(N.ProceedingsVoteTime), wording, consensus, item.Stage, groupId);
            if (!votes.TryGetValue(voteId, out var previous))
            {
                votes[voteId] = (vote, agendaId.HasValue);
                continue;
            }

            // The same vote can be listed under a group and under one of its items: the direct agenda link wins as the vote's
            // item, and the group is kept from wherever it was named.
            var group = previous.Vote.GroupId ?? groupId;
            votes[voteId] = !previous.Linked && agendaId.HasValue
                ? (vote with { GroupId = group }, true)
                : (previous.Vote with { GroupId = group }, previous.Linked);
        }

        var references = votes.Values.Select(v => v.Vote).ToList();
        var voted = references.Select(v => v.GroupId).OfType<long>().ToHashSet();
        var groups = new Dictionary<long, (List<string> Numbers, List<long> Items)>();
        foreach (var discussion in document.All(N.Discussion))
        {
            if (discussion.OptionalId(N.DiscussionGroupId) is not { } id || !voted.Contains(id))
            {
                continue;
            }

            var (itemId, agendaId, _, item) = Discussion(discussion);

            if (!groups.TryGetValue(id, out var group))
            {
                group = ([], []);
                groups.Add(id, group);
            }

            if (agendaId is null)
            {
                // The group's own discussion: its items' agenda numbers, comma-separated.
                group.Numbers.AddRange((item.Number ?? "").Split(',').Select(AgendaNumber).Where(n => n.Length > 0 && !group.Numbers.Contains(n)));
            }
            else if (!group.Items.Contains(itemId))
            {
                group.Items.Add(itemId);
                items.TryAdd(itemId, item);
            }
        }

        var groupItems = groups.Values.SelectMany(g => g.Items).ToHashSet();
        var kept = references.Select(v => v.AgendaItemId).ToHashSet();
        return new ParsedProceedings(
            items.Values.Where(i => kept.Contains(i.Id) || groupItems.Contains(i.Id)).ToList(),
            references,
            groups.ToDictionary(g => g.Key, g => new ParsedItemGroup(g.Key, g.Value.Numbers, g.Value.Items)),
            Speeches(document, kept));
    }

    /// <summary>
    /// Design 8.29.1: who spoke under each discussion whose item has a vote (<paramref name="kept"/>), in the order the
    /// proceedings list them: the speech's id, the MP's <c>asm_id</c> (none for anyone else), the name and post as given,
    /// and the times. A speech listed twice (under a group and one of its items) is kept once, under the first.
    /// </summary>
    private static List<ParsedSpeech> Speeches(XDocument document, HashSet<long> kept)
    {
        var speeches = new List<ParsedSpeech>();
        var seen = new HashSet<long>();
        foreach (var discussion in document.All(N.Discussion))
        {
            var (itemId, _, _, _) = Discussion(discussion);
            if (!kept.Contains(itemId))
            {
                continue;
            }

            foreach (var e in discussion.Children(N.Speeches).SelectMany(k => k.Children(N.Speech)))
            {
                var id = e.RequiredId(N.SpeechId);
                if (!seen.Add(id) || e.TextOf(N.SpeakerName) is not { } name)
                {
                    continue;
                }

                speeches.Add(new ParsedSpeech(
                    id, itemId, e.OptionalId(N.SpeakerPersonId), name, e.TextOf(N.SpeakerRole),
                    e.TextOf(N.SpeechFrom) is null ? null : e.RequiredTimeOf(N.SpeechFrom),
                    e.TextOf(N.SpeechTo) is null ? null : e.RequiredTimeOf(N.SpeechTo)));
            }
        }

        return speeches;
    }

    /// <summary>One <c>darbotvarkes-klausimas</c> of the proceedings: its item's key, its agenda link and group when it has them, and the item.</summary>
    private static (long ItemId, long? AgendaId, long? GroupId, ParsedAgendaItem Item) Discussion(XElement discussion)
    {
        var discussionId = discussion.OptionalId(N.DiscussionId);
        var agendaId = discussion.OptionalId(N.DiscussionAgendaId);
        var groupId = discussion.OptionalId(N.DiscussionGroupId);
        var itemId = agendaId ?? (checked(DiscussionIdOffset + discussionId)
            ?? throw new SeimasFormatException($"<{N.Discussion}> has no {N.DiscussionId} or {N.DiscussionAgendaId}."));
        var (title, number) = BillInTitle(discussion.TextOf(N.Name) ?? "");
        return (itemId, agendaId, groupId, new ParsedAgendaItem(itemId, discussion.TextOf(N.DiscussionNumber), title, discussion.TextOf(N.Stage), number, null));
    }

    /// <summary>
    /// An agenda number as both services can be matched by: the agenda writes "1 -  5. 1.", a group's discussion in the
    /// proceedings "1 -  5. 1" (register E16). Runs of white space are one space, and a trailing dot is dropped.
    /// </summary>
    internal static string AgendaNumber(string number) =>
        string.Join(' ', number.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.').TrimEnd();

    /// <summary>
    /// The bill an item is about, from its title (the open data gives the number nowhere else): the first registration number
    /// of the title's last "(Nr. …)" part, as lrs.lt writes it but without a revision (<see cref="BillNumbers"/>;
    /// <c>(Nr. XIVP-4009GR(2), XVP-1235)</c> is XIVP-4009GR, the package's main bill). The part is cut off the title when it
    /// ends it; a title without such a part names no bill (a procedural item).
    /// </summary>
    internal static (string Title, string? Number) BillInTitle(string title)
    {
        // Right to left: the last part that holds a bill's number (a law's own "(Nr. IX-123)" holds none).
        foreach (Match match in BillNumbersPart().Matches(title))
        {
            if (BillNumbers.First(match.Groups["numbers"].Value) is { } number)
            {
                var ends = string.IsNullOrWhiteSpace(title[(match.Index + match.Length)..]);
                return (ends ? title[..match.Index].TrimEnd() : title, number);
            }
        }

        return (title, null);
    }

    /// <summary>Totals and the per-MP rows of one vote. Without a totals element the document is empty (unknown vote).</summary>
    public static ParsedVoteResult? VoteResult(byte[] body)
    {
        var document = XmlRead.Load(body);
        var totals = document.All(N.Totals).FirstOrDefault();
        if (totals is null)
        {
            return null;
        }

        var ballots = document.All(N.Ballot)
            .Select(b => new ParsedBallot(
                b.OptionalId(N.PersonId),
                b.Required(N.FirstName),
                b.Required(N.LastName),
                b.Optional(N.Faction),
                VoteRules.Choice(b.Raw(N.Choice))))
            .ToList();
        var counts = new VoteTotals(totals.OptionalCount(N.For), totals.OptionalCount(N.Against), totals.OptionalCount(N.Abstain), totals.OptionalCount(N.Voted), totals.OptionalCount(N.Seats));
        return new ParsedVoteResult(
            (totals.Enclosing(N.ResultVote) ?? throw new SeimasFormatException($"<{N.Totals}> is not inside a <{N.ResultVote}>.")).RequiredId(N.VoteId),
            counts,
            VoteRules.OfficialNote(totals.Optional(N.Note), counts, ballots.Select(b => b.Choice).ToList()),
            ballots);
    }

    /// <summary>
    /// The Seimas bills among the day's TAIS projects (design 7.2): each <c>Document</c> whose <c>projectRegistrationNo</c> is
    /// a bill's number (<see cref="BillNumbers.Whole"/>); other institutions' projects are skipped. One per bill, in the
    /// answer's order: when the answer holds several revisions of a bill, the highest revision's document wins (its text,
    /// and so its title and link, is the current one), and of documents with the same revision the first; the day of
    /// registration is the earliest any of them names, since a revision's own chronology may hold only its own. A missing title
    /// is null; a link is kept only when it is an absolute https address.
    /// </summary>
    public static IReadOnlyList<ParsedProject> Projects(byte[] body) =>
        XmlRead.Load(body).All(N.Project)
            .Select((e, order) => (Row: e, Order: order, Bill: BillNumbers.Whole(e.Optional(N.ProjectNumber) ?? "")))
            .Where(d => d.Bill is not null)
            .GroupBy(d => d.Bill!.Value.Number, StringComparer.Ordinal)
            .Select(g => (Latest: g.OrderByDescending(d => d.Bill!.Value.Revision).ThenBy(d => d.Order).First(),
                RegisteredOn: g.Select(d => BillOutcomeRules.RegisteredOn(Chronology(d.Row))).Min(),
                PreparedBy: g.Where(d => d.Bill!.Value.Revision == 1).Select(d => PreparedBy(d.Row)).FirstOrDefault(p => p is not null)))
            .OrderBy(d => d.Latest.Order)
            .Select(d => new ParsedProject(
                d.Latest.Bill!.Value.Number, d.Latest.Row.Optional(N.ProjectTitle), HttpsLink(d.Latest.Row.Optional(N.ProjectUrl)), BillOutcomeRules.Of(Chronology(d.Latest.Row)))
            {
                RegisteredOn = d.RegisteredOn,
                PreparedBy = d.PreparedBy,
            })
            .ToList();

    /// <summary>Who prepared a TAIS project, with commas between; null when it names nobody.</summary>
    private static string? PreparedBy(XElement project) =>
        project.Children(N.PreparedBy).SelectMany(p => p.Children(N.PreparedByName)).Select(n => n.Value.Trim()).Where(n => n.Length > 0).ToList() is { Count: > 0 } names
            ? string.Join(", ", names)
            : null;

    /// <summary>The status chronology of a TAIS project, oldest first as the answer lists it; a line without a day or an event is left out.</summary>
    private static List<ChronologyEntry> Chronology(XElement project) =>
        project.All(N.StatusChronology)
            .SelectMany(c => c.Children(N.ChronologyEntry))
            .Select(e => (Day: ChronologyDay(e.TextOf(N.ChronologyFrom)), Event: e.Children(N.ChronologyEvent).FirstOrDefault()?.Optional(N.ChronologyEventName), Note: e.TextOf(N.ChronologyNote)))
            .Where(e => e.Day is not null && e.Event is not null)
            .Select(e => new ChronologyEntry(e.Day!.Value, e.Event!, e.Note))
            .ToList();

    /// <summary>The day of "2026-12-17 00:00:00", or null.</summary>
    private static DateOnly? ChronologyDay(string? text) =>
        text is { Length: >= 10 } && DateOnly.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    /// <summary>The kinds of TAIS's related documents that are a main committee's conclusion (design 8.32.3).</summary>
    public static readonly IReadOnlySet<string> ConclusionSorts =
        new HashSet<string>(["Pagrindinio komiteto išvada", "Pagrindinio komiteto papildoma išvada"], StringComparer.Ordinal);

    /// <summary>
    /// Design 8.32.3: the main committees' conclusions TAIS links to Seimas bills (related documents of those kinds, e-seimas
    /// documents of the kind TAK), a document once.
    /// </summary>
    public static IReadOnlyList<ParsedConclusionLink> ConclusionLinks(byte[] body) =>
        XmlRead.Load(body).All(N.RelatedDoc)
            .Select(e => (Sort: e.Optional(N.RelatedSort), Kind: e.Optional(N.RelatedKind), Id: e.Optional(N.RelatedId)?.ToLowerInvariant(),
                Bill: BillNumbers.Whole(e.Optional(N.RelatedNumber) ?? "")))
            .Where(d => d.Sort is not null && ConclusionSorts.Contains(d.Sort) && d.Kind == "TAK" && d.Id is not null && DocumentIdPattern().IsMatch(d.Id)
                && d.Bill is not null)
            .Select(d => new ParsedConclusionLink(d.Id!, d.Bill!.Value.Number))
            .DistinctBy(d => d.DocumentId)
            .ToList();

    [GeneratedRegex(@"^[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex DocumentIdPattern();

    private static string? HttpsLink(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? text : null;
}
