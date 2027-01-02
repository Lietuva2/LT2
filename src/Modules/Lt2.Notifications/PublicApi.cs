using Lt2.SharedKernel;

namespace Lt2.Notifications;

/// <summary>Sends due outbox messages. Called in a loop by the worker.</summary>
public interface INotificationsDispatcher
{
    /// <summary>
    /// Claims one batch of due messages, sign-in and confirmation codes first (design 6.8), sends them with no transaction open
    /// over a connection kept from the previous batch (closed when a call finds nothing to send), finishes each in its own, and
    /// returns how many were handled (sent or failed). A code that comes due meanwhile ends the batch after the message being sent.
    /// </summary>
    Task<int> DispatchDueAsync(CancellationToken cancellationToken);

    /// <summary>Deletes messages that gave up more than 30 days ago (design 6.8: the outbox forgets); returns how many.</summary>
    Task<int> PurgeFailedAsync(CancellationToken cancellationToken);
}

/// <summary>Sends waiting phone notifications (design 8.34). Called in a loop by the worker.</summary>
public interface IPushDispatcher
{
    /// <summary>
    /// Takes one batch of waiting notifications, sends each to its browser's push service, and returns how many it took. One the
    /// service could not take now is tried again later, for a day; a device whose subscription ended is forgotten. Nothing is
    /// sent where the site has no push key.
    /// </summary>
    Task<int> DispatchDueAsync(CancellationToken cancellationToken);
}

/// <summary>A browser the person turned phone notifications on in (design 8.34).</summary>
/// <param name="Id">The SHA-256 of the browser's address at its push service, which that browser can work out: "this device".</param>
/// <param name="Service">One of <see cref="PushServices"/>.</param>
public sealed record PushDeviceInfo(string Id, string Service, DateTimeOffset AddedAt);

/// <summary>
/// Phone notifications about the bills a member follows (design 8.34): the devices they are turned on in. Every operation is the
/// person's own.
/// </summary>
public interface IPushNotices
{
    /// <summary>The site's public key, which a browser subscribes to; null where the site offers no phone notifications.</summary>
    string? PublicKey { get; }

    Task<IReadOnlyList<PushDeviceInfo>> DevicesAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Turns notifications on in the browser that made this subscription, and sends it a first one; the same browser again only
    /// keeps its keys current, and one that told another account tells this one alone. A browser whose push service gave it another
    /// address names the device it was (<paramref name="replaces"/>): one of the person's own is replaced, with what waits for it and
    /// the day it was added, and nothing is said; when it is not theirs (any more), nothing changes. <c>push.not-offered</c>,
    /// <c>push.browser-unsupported</c> (a push service not on the list), <c>push.subscription-invalid</c>, <c>member.required</c>.
    /// </summary>
    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> AddAsync(
        Guid userId, string? endpoint, string? p256dh, string? auth, string? replaces, CancellationToken cancellationToken);

    /// <summary>Forgets one of the person's devices, with what waits to go to it; one that is not theirs changes nothing.</summary>
    Task RemoveAsync(Guid userId, string id, CancellationToken cancellationToken);
}

/// <summary>
/// Makes the outbox messages that gave up after their retries due again (design 6.3, 6.8: the worker's <c>jobs outbox-retry</c>),
/// for after a fault that outlasted the retries has been put right.
/// </summary>
public interface IOutboxRetry
{
    /// <summary>Each message that gave up is due at once with no attempts counted; returns how many.</summary>
    Task<int> RetryFailedAsync(CancellationToken cancellationToken);

    /// <summary>How many messages have given up and would be due again.</summary>
    Task<int> CountFailedAsync(CancellationToken cancellationToken);
}

/// <summary>Whether emails go (design 9.4), for the web host's <c>/health/email</c>, which an outside monitor reads.</summary>
public interface IOutboxHealth
{
    /// <summary>The words of <see cref="Lt2.Vocabulary.EmailAlertCodes"/> for what has stopped; empty when all is well.</summary>
    Task<IReadOnlyList<string>> StoppedAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The last good run of each thing that must happen again and again (design 9.4), told by whoever runs it, for the alerts.
/// </summary>
public interface IPulses
{
    /// <summary>It ran and did its work.</summary>
    Task GoodAsync(string name, CancellationToken cancellationToken);

    /// <summary>It ran and failed.</summary>
    Task FailedAsync(string name, CancellationToken cancellationToken);

    /// <summary>It is switched off: nothing is expected of it.</summary>
    Task ForgetAsync(string name, CancellationToken cancellationToken);
}

/// <summary>The names <see cref="IPulses"/> knows, besides the outbox's own.</summary>
public static class PulseNames
{
    /// <summary>The run that reads the draft agenda documents (design 8.4).</summary>
    public const string AgendaDocuments = "agenda-documents";

    /// <summary>A backup was made and copied away; the backup script says so with <c>jobs backup-done</c> (design 6.3).</summary>
    public const string Backup = "backup";
}

/// <summary>Looks at every alert and emails the receivers what changed (design 9.4); the worker runs it every five minutes.</summary>
public interface IAlertCheck
{
    /// <summary>Returns how many emails it wrote.</summary>
    Task<int> RunAsync(CancellationToken cancellationToken);
}

/// <summary>One alert as the staff see it (design 9.4).</summary>
/// <param name="Kind">One of <see cref="Lt2.Vocabulary.AlertKinds"/>.</param>
/// <param name="State">One of <see cref="Lt2.Vocabulary.AlertStates"/>.</param>
/// <param name="Since">Since when it says so; null before the first check.</param>
/// <param name="CheckedAt">When it was last looked at; null before the first check.</param>
/// <param name="Detail">What was seen, one sentence, while it is raised.</param>
/// <param name="Received">Whether anyone gets it.</param>
public sealed record AlertInfo(string Kind, string State, DateTimeOffset? Since, DateTimeOffset? CheckedAt, string? Detail, bool Received);

/// <summary>The alerts, and the kinds the person asking chose.</summary>
public sealed record AlertsInfo(IReadOnlyList<AlertInfo> Alerts, IReadOnlyList<string> Mine);

/// <summary>
/// Which alerts a moderator or an administrator gets (design 9.4), each choosing for themselves; the emails go to their
/// account's address, for as long as they hold an activated staff role.
/// </summary>
public interface IAlertChoices
{
    Task<AlertsInfo> GetAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Replaces the alerts the person gets; audited. An alert no longer chosen and not yet sent is withdrawn.</summary>
    Task<Result<Unit>> ChooseAsync(IReadOnlyList<string> kinds, StaffActor person, CancellationToken cancellationToken);

    /// <summary>Sends the person a test email the way an alert goes.</summary>
    Task<Result<Unit>> TestAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>An email ready to send: plain text always, light HTML optionally.</summary>
/// <param name="Stream">
/// The email stream (design 8.19.3), set by the dispatcher from the outbox kind (<c>EmailStreams</c>): <c>codes</c> (or
/// <c>null</c>, as a template leaves it) for sign-in codes and account security, from <c>Email:Smtp:FromAddress</c> over
/// <c>Email:Smtp</c>; <c>notices</c>, from <c>Email:Notices:FromAddress</c> and, when configured, over <c>Email:Notices:Smtp</c>;
/// <c>mp</c> for MP mail, from <c>Email:Mp:FromAddress</c> and, when configured, over <c>Email:Mp:Smtp</c>; <c>alerts</c> for the
/// site's operators, from <c>Email:Alerts:FromAddress</c> and, when configured, over <c>Email:Alerts:Smtp</c>. So trouble on one
/// cannot block the others.
/// </param>
/// <param name="Headers">Extra headers, for example <c>List-Unsubscribe</c> and <c>List-Unsubscribe-Post</c>.</param>
public sealed record EmailMessage(
    string To, string Subject, string TextBody, string? HtmlBody, string? Stream = null, IReadOnlyDictionary<string, string>? Headers = null);

/// <summary>Delivers email. SMTP today; the provider is chosen later (design section 12).</summary>
public interface IEmailTransport
{
    /// <summary>Sends one message on a connection of its own.</summary>
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);

    /// <summary>
    /// A connection for a run of batches: every message sent through it shares it, until it is disposed. Without an override
    /// each message is sent on its own (<see cref="SendAsync"/>).
    /// </summary>
    Task<IEmailConnection> ConnectAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IEmailConnection>(new Transports.MessageByMessage(this));
}

/// <summary>A connection to the mail server, held by the dispatcher while messages are due.</summary>
public interface IEmailConnection : IAsyncDisposable
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// One record as frozen in a summary when it went. No person: counts, the surge note, arguments without authors, and the
/// organisations named under it (design 8.14.4; null in a snapshot made before the line was kept) and the supported proposals
/// (design 8.33.5; null when none is named).
/// </summary>
public sealed record DigestItemInfo(
    string BillNumber,
    string BillTitle,
    string? Stage,
    DateOnly? PlannedDate,
    int For,
    int ForOlderThan30Days,
    int Against,
    int AgainstOlderThan30Days,
    int? SurgeSharePercent,
    int? SurgeWindowHours,
    IReadOnlyList<Lt2.SharedKernel.DigestReason> Reasons,
    int? ForReasonCount = null,
    int? AgainstReasonCount = null,
    IReadOnlyList<Lt2.SharedKernel.DigestOrganisation>? Organisations = null,
    DigestItemCommittee? Committee = null,
    Lt2.SharedKernel.DigestProposals? Proposals = null)
{
    /// <summary>The bill's readable title (design 8.13.1), which leads with the official one under it; null for none.</summary>
    public string? PlainTitle { get; init; }

    /// <summary>Of each side, the confirmed persons (design 6.6); null when too few to say.</summary>
    public int? ForConfirmed { get; init; }

    public int? AgainstConfirmed { get; init; }
}

/// <summary>
/// A weekly summary's bill with a committee day in its week (design 8.32.5): the committee's address and name, the day and its
/// sitting's start; <paramref name="Only"/> when the bill is in the summary for that alone, so it goes only to the committee's
/// members.
/// </summary>
public sealed record DigestItemCommittee(string Committee, string CommitteeName, DateOnly Day, DateTimeOffset? StartsAt, bool Only);

/// <summary>A summary run (design 8.7, 8.19) as its public copy shows it: without MP-specific figures and never which MPs.</summary>
/// <param name="Status">
/// <c>prepared</c>, <c>dry-run</c>, <c>sent</c>, <c>cancelled</c> or <c>dropped</c> (design 8.19.1); dry runs, sent and cancelled
/// ones are public.
/// </param>
/// <param name="CreatedAt">When it was prepared.</param>
/// <param name="MpCount">How many MPs it went to, or would have as a dry run.</param>
/// <param name="SentCount">How many MPs it was sent to (a sent run).</param>
/// <param name="SentAt">When it went.</param>
/// <param name="DueAt">When it goes (a prepared run) or was due.</param>
/// <param name="Statement">A declined run's statement, shown on its copy; never who declined it.</param>
/// <param name="ApprovedAt">When a moderator approved it ("Patvirtinti"); never who.</param>
public sealed record DigestRunInfo(
    Guid Id,
    string Kind,
    DateOnly RunDate,
    DateOnly? SittingDate,
    DateTimeOffset CreatedAt,
    string Status,
    int MpCount,
    IReadOnlyList<DigestItemInfo> Items,
    int SentCount = 0,
    DateTimeOffset? SentAt = null,
    DateTimeOffset? DueAt = null,
    string? Statement = null,
    DateTimeOffset? ApprovedAt = null);

/// <summary>
/// Sending as it is now (design 8.19.1): <paramref name="Mode"/> <c>off</c> or <c>automatic</c>; <paramref name="Setting"/> what
/// <c>Digest:Sending</c> says; <paramref name="Lock"/> why it is off although the setting says otherwise (<c>no-introduction</c>,
/// <c>not-caught</c>), or null.
/// </summary>
public sealed record DigestSending(string Mode, string Setting, string? Lock);

/// <summary>
/// An argument of a summary on the moderators' screen (design 8.19.2): its id while the summary is prepared (for "Paslėpti"),
/// null in one gone; <paramref name="Replacement"/>: it came in for a hidden one ("Įtrauktas vietoj paslėpto").
/// </summary>
public sealed record DigestReviewReason(Guid? Id, string Side, string Text, int Endorsements, bool Replacement)
{
    /// <summary>The proposals it is about (design 8.33.7).</summary>
    public IReadOnlyList<DigestReasonProposal> Proposals { get; init; } = [];
}

/// <summary>
/// A bill of a summary on the moderators' screen: for a prepared one its numbers now, whether a moderator holds it
/// (<paramref name="Held"/>: it drops out unless released) and whether it is no longer open (<paramref name="Gone"/>: it drops out).
/// </summary>
public sealed record DigestReviewItem(
    Guid RecordId,
    string BillNumber,
    string BillTitle,
    string? Stage,
    DateOnly? PlannedDate,
    int For,
    int ForOlderThan30Days,
    int Against,
    int AgainstOlderThan30Days,
    int? SurgeSharePercent,
    int? SurgeWindowHours,
    bool Held,
    bool Gone,
    IReadOnlyList<DigestReviewReason> Reasons,
    int? ForReasonCount = null,
    int? AgainstReasonCount = null,
    IReadOnlyList<Lt2.SharedKernel.DigestOrganisation>? Organisations = null,
    Lt2.SharedKernel.DigestProposals? Proposals = null,
    string? Leaves = null)
{
    /// <summary>The bill's readable title (design 8.13.1), which leads with the official one under it; null for none.</summary>
    public string? PlainTitle { get; init; }

    /// <summary>Of each side, the confirmed persons (design 6.6); null when too few to say.</summary>
    public int? ForConfirmed { get; init; }

    public int? AgainstConfirmed { get; init; }
}

/// <summary>
/// A summary as the moderators' screen shows it (design 8.19.2, owner 2026-11-17): the common text once, as MPs read it. A
/// prepared one with its numbers now and <paramref name="MpCount"/> the MPs it would go to now; a gone one as it went.
/// </summary>
public sealed record DigestReview(
    Guid Id,
    string Kind,
    DateOnly RunDate,
    DateOnly? SittingDate,
    DateTimeOffset PreparedAt,
    DateTimeOffset? DueAt,
    string Status,
    int MpCount,
    int SentCount,
    DateTimeOffset? SentAt,
    DateTimeOffset? ApprovedAt,
    string? Statement,
    IReadOnlyList<DigestReviewItem> Items);

/// <summary>
/// The prepared summary nobody has approved or declined yet that goes first, for the staff notice on every page (design 8.19.2):
/// when it goes, how many bills and arguments.
/// </summary>
public sealed record DigestPending(DateTimeOffset DueAt, int Bills, int Reasons);

/// <summary>
/// Summaries to MPs (design 8.4, 8.7, 8.19): prepared for review by the rules, and gone at their time as design 8.19 says;
/// nobody approves them (owner, 2026-11-17).
/// </summary>
public interface IDigests
{
    /// <summary>
    /// Prepares the weekly and before-vote summaries whose preparation time has come at <paramref name="now"/> (telling the
    /// moderators), then lets go every prepared one whose time has come; returns those prepared or gone, as they are now.
    /// </summary>
    Task<IReadOnlyList<DigestRunInfo>> RunDueAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// One urgent summary for a record, approved by a moderator (that is its review): it goes at once, sent while sending is on;
    /// may exceed the weekly ceiling by one.
    /// </summary>
    Task<Lt2.SharedKernel.Result<DigestRunInfo>> UrgentAsync(Guid recordId, string statement, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>Sending as it is now, with its locks (design 8.19.1).</summary>
    Task<DigestSending> SendingAsync(CancellationToken cancellationToken);

    /// <summary>
    /// "Patvirtinti" (design 8.19.2, owner 2026-11-17): a moderator marks a prepared summary reviewed. It still goes at its own
    /// time; nothing is sent earlier, and hiding arguments and holding bills stay possible until then. Audited.
    /// <c>digest.not-found</c>, <c>digest.not-prepared</c> (gone, declined or approved already).
    /// </summary>
    Task<Lt2.SharedKernel.Result<DigestRunInfo>> ApproveAsync(Guid runId, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>
    /// "Nesiųsti" (design 8.19.2): declines a prepared summary with a statement of at least 20 characters, public on its copy,
    /// which holds the bills and arguments as they were then. <c>digest.not-found</c>, <c>digest.not-prepared</c>.
    /// </summary>
    Task<Lt2.SharedKernel.Result<DigestRunInfo>> CancelAsync(Guid runId, string statement, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>The public summaries (dry runs, sent and declined ones), newest first.</summary>
    Task<IReadOnlyList<DigestRunInfo>> ListAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<DigestRunInfo>> OnDateAsync(DateOnly date, CancellationToken cancellationToken);

    /// <summary>The public summaries that held one record, newest first; each run carries only that record's frozen item.</summary>
    Task<IReadOnlyList<DigestRunInfo>> ForRecordAsync(Guid recordId, CancellationToken cancellationToken);

    /// <summary>
    /// The Vilnius day the next summary holding an open, eligible record goes (design 8.12.2, owner 2026-11-18): a prepared
    /// summary's own day when one holds it (its bills are fixed), otherwise the day the rules give now
    /// (<c>DigestRules.NextSendingDay</c>); null when no such summary is known or the record is held or not open.
    /// </summary>
    Task<DateOnly?> NextForRecordAsync(Guid recordId, CancellationToken cancellationToken);

    /// <summary>
    /// The moderators' summaries screen (design 8.19.2): the prepared summaries first, soonest first, each with its numbers now and
    /// its chosen arguments (an argument hidden since is replaced here and stays replaced), then the latest gone ones.
    /// </summary>
    Task<IReadOnlyList<DigestReview>> ReviewAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The prepared summary that goes first among those nobody approved or declined, or null; read for staff accounts on every
    /// page (design 8.19.2).
    /// </summary>
    Task<DigestPending?> PendingAsync(CancellationToken cancellationToken);
}

/// <summary>An MP's choice of summaries as the MP's own page shows it (design 8.19.4). Shown to nobody else.</summary>
/// <param name="Frequency"><c>default</c>, <c>weekly</c>, <c>before-vote</c> or <c>stopped</c>.</param>
/// <param name="ExtraAddress">The extra recipient as written, confirmed or waiting for the official address's confirmation.</param>
public sealed record MpMailChoice(string Slug, string FirstName, string LastName, string Frequency, string? ExtraAddress, bool ExtraConfirmed);

/// <summary>
/// The MP's own summary preferences without an account (design 8.19.4): every call takes the link's token, answers the same
/// (<c>mp-mail.not-found</c>) for an unknown and a wrong token, and confirms every change by email to the official address.
/// Nothing here is logged with a token, an address or a choice.
/// </summary>
public interface IMpMail
{
    Task<Lt2.SharedKernel.Result<MpMailChoice>> GetAsync(string token, CancellationToken cancellationToken);

    /// <summary>Sets the frequency; <c>mp-mail.frequency-invalid</c>.</summary>
    Task<Lt2.SharedKernel.Result<MpMailChoice>> SetFrequencyAsync(string token, string frequency, CancellationToken cancellationToken);

    /// <summary>The one-click stop (RFC 8058): "Nesiųsti", and nothing else.</summary>
    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> StopAsync(string token, CancellationToken cancellationToken);

    /// <summary>"Atsiųsti naują nuorodą": the old token stops working and a new link goes to the official address.</summary>
    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> RenewAsync(string token, CancellationToken cancellationToken);

    /// <summary>Asks for an extra recipient: a confirmation link (24 hours, one use) goes to the official address. <c>mp-mail.address-invalid</c>.</summary>
    Task<Lt2.SharedKernel.Result<MpMailChoice>> AskExtraAsync(string token, string address, CancellationToken cancellationToken);

    /// <summary>Removes the extra recipient; the address is deleted.</summary>
    Task<Lt2.SharedKernel.Result<MpMailChoice>> RemoveExtraAsync(string token, CancellationToken cancellationToken);

    /// <summary>The official address confirms the extra recipient (the link's token); copies go from the next summary.</summary>
    Task<Lt2.SharedKernel.Result<MpMailChoice>> ConfirmExtraAsync(string confirmToken, CancellationToken cancellationToken);

    /// <summary>"Nebegauti kopijų" from a copy: the extra address is removed.</summary>
    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> StopCopiesAsync(string stopToken, CancellationToken cancellationToken);

    /// <summary>The same choice for a linked account (design 8.19.4), by the MP's person number; the host checked the link.</summary>
    Task<Lt2.SharedKernel.Result<MpMailChoice>> ForPersonAsync(long seimasPersonId, CancellationToken cancellationToken);

    /// <summary>Sets the frequency for a linked account in a passkey session; confirmed by email to the official address too.</summary>
    Task<Lt2.SharedKernel.Result<MpMailChoice>> SetForPersonAsync(long seimasPersonId, string frequency, CancellationToken cancellationToken);

    /// <summary>
    /// An office member's own choice of copies of their MP's summaries (design 8.19.3, owner 2026-11-17), independent of the MP's;
    /// the host checked that the account is that MP's office member. <c>mp.not-found</c>.
    /// </summary>
    Task<Lt2.SharedKernel.Result<OfficeCopyChoice>> OfficeCopiesAsync(Guid userId, long seimasPersonId, CancellationToken cancellationToken);

    /// <summary>Changes it, for the member only and without any email; <c>mp-mail.frequency-invalid</c>.</summary>
    Task<Lt2.SharedKernel.Result<OfficeCopyChoice>> SetOfficeCopiesAsync(Guid userId, long seimasPersonId, string frequency, CancellationToken cancellationToken);
}

/// <summary>An office member's own choice of copies (design 8.19.3): the MP by name and the member's frequency.</summary>
public sealed record OfficeCopyChoice(string Slug, string FirstName, string LastName, string Frequency);

/// <summary>One version of the introduction letter (design 8.19.5).</summary>
public sealed record IntroductionVersion(int Version, string Subject, string Text, string SignerName, string SignerRole, DateTimeOffset WrittenAt, DateTimeOffset? SentAt);

/// <summary>
/// The administrator's view of the introduction letter: the version being written or last sent, the versions already sent,
/// how many sitting MPs would get it now (no letter yet, not suppressed, not stopped), and whether MP mail may leave here.
/// </summary>
public sealed record IntroductionState(IntroductionVersion? Current, IReadOnlyList<IntroductionVersion> Sent, int WouldGoTo, bool MailMayLeave);

/// <summary>The letter as an administrator writes it: subject, plain paragraphs, the signer's name and role.</summary>
public sealed record IntroductionDraft(string Subject, string Text, string SignerName, string SignerRole);

/// <summary>A sitting MP whose official address is suppressed (design 8.19.6), with the entry's reason and date. Staff only.</summary>
public sealed record SuppressedMp(Guid EntryId, string Slug, string FirstName, string LastName, string Reason, DateTimeOffset Since);

/// <summary>The suppression list as the screen "Nesiunčiama" shows it: the sitting MPs on it, and how many other entries.</summary>
public sealed record SuppressionView(IReadOnlyList<SuppressedMp> Mps, int Others);

/// <summary>
/// What administrators do with MP mail (design 8.19.5, 8.19.6): the introduction letter (write, test copy, send once per MP) and
/// the suppression list. Each change is audited without an address.
/// </summary>
public interface IMpMailAdministration
{
    Task<IntroductionState> IntroductionAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Saves the letter: a version never sent is changed in place; once a version has been sent, a changed text is a new version.
    /// <c>introduction.invalid</c>.
    /// </summary>
    Task<Lt2.SharedKernel.Result<IntroductionVersion>> SaveIntroductionAsync(IntroductionDraft draft, StaffActor administrator, CancellationToken cancellationToken);

    /// <summary>A test copy of the current version to the administrator's own address; <c>introduction.none</c>.</summary>
    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> SendIntroductionTestAsync(string ownAddress, StaffActor administrator, CancellationToken cancellationToken);

    /// <summary>
    /// Sends the current version to every sitting MP with an official address who has had none and is not suppressed; returns
    /// how many. <c>introduction.none</c>, <c>mp-mail.not-caught</c> (invented data, mail not caught).
    /// </summary>
    Task<Lt2.SharedKernel.Result<int>> SendIntroductionAsync(StaffActor administrator, CancellationToken cancellationToken);

    /// <summary>The versions sent, newest first, as the public page shows them (design 8.19.5).</summary>
    Task<IReadOnlyList<IntroductionVersion>> SentIntroductionsAsync(CancellationToken cancellationToken);

    Task<SuppressionView> SuppressionAsync(CancellationToken cancellationToken);

    /// <summary>Adds an address by hand (stored only hashed), with a statement; <c>mp-mail.address-invalid</c>, <c>suppression.exists</c>.</summary>
    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> SuppressAsync(string address, string statement, StaffActor administrator, CancellationToken cancellationToken);

    /// <summary>Removes an entry, by its id or by the address typed, with a statement; <c>suppression.not-found</c>.</summary>
    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> UnsuppressAsync(Guid? entryId, string? address, string statement, StaffActor administrator, CancellationToken cancellationToken);
}

/// <summary>
/// A bill the person follows, with its planned date or its last stage result, and the moment after which its texts can be new to
/// the person (design 8.11.8: from the follow's own moment).
/// </summary>
public sealed record FollowedBill(Lt2.SharedKernel.BillFacts Bill, Lt2.SharedKernel.PlannedDate? Planned, Lt2.SharedKernel.StageVoteFacts? LastStageResult, DateTimeOffset NewSince);

/// <summary>The person's own follows (design 8.11.2, 8.14.14); there is no limit on how many.</summary>
public sealed record MyFollows(
    IReadOnlyList<FollowedBill> Bills,
    IReadOnlyList<Lt2.SharedKernel.MpFacts> Mps,
    IReadOnlyList<Lt2.SharedKernel.OrganisationFacts> Organisations,
    IReadOnlyList<FollowedMember>? Members = null);

/// <summary>The person's tags (design 8.11.9): those they follow, in the order they followed them, those suggested to them, and every tag there is, by name.</summary>
public sealed record MyTags(
    IReadOnlyList<Lt2.SharedKernel.TagFacts> Followed, IReadOnlyList<Lt2.SharedKernel.TagFacts> Suggested, IReadOnlyList<Lt2.SharedKernel.TagFacts> All);

/// <summary>A member with a public profile the person follows (design 8.25.5): the public id and the display name.</summary>
public sealed record FollowedMember(string ProfileId, string DisplayName)
{
    /// <summary>Whether the name is the one the person confirmed and asked to show (design 6.2, "Confirmed name").</summary>
    public bool NameConfirmed { get; init; }
}

/// <summary>
/// Which follow emails are on: planned and voted bills (design 8.11.2), organisations' statements (design 8.14.14), MPs' responses
/// on followed bills (design 8.20.1), followed members' arguments (design 8.25.5), comments under the person's own arguments
/// (design 8.23.9), what became of the proposals the person supports (design 8.33.8), new proposals to followed bills (design 8.33.9); and, off until turned on,
/// the bills registered with a followed tag and what the Seimas does with the bills that have one (design 8.11.9).
/// </summary>
public sealed record NoticeSettings(bool Planned, bool Voted, bool Statements = true, bool Responses = true, bool Members = true, bool Comments = true, bool Proposals = true, bool NewProposals = true, PhoneKinds? Phone = null,
    bool TagNew = false, bool TagSeimas = false);

/// <summary>Which of the same kinds the person's phones show (design 8.34.1), apart from the emails' switches.</summary>
public sealed record PhoneKinds(bool Planned, bool Voted, bool NewProposals, bool Responses, bool Statements, bool Members, bool Comments, bool Proposals,
    bool TagNew = false, bool TagSeimas = false);

/// <summary>
/// A change of the choices (design 8.34.1): only what is named changes, null stays as it is now. So a page opened earlier never
/// brings back what the person turned off elsewhere meanwhile (another tab, the emails' stop link).
/// </summary>
public sealed record NoticeChange(
    bool? Planned = null, bool? Voted = null, bool? Statements = null, bool? Responses = null, bool? Members = null, bool? Comments = null, bool? Proposals = null, bool? NewProposals = null,
    PhoneChange? Phone = null, bool? TagNew = null, bool? TagSeimas = null);

/// <summary>The same for what the phones show.</summary>
public sealed record PhoneChange(
    bool? Planned = null, bool? Voted = null, bool? NewProposals = null, bool? Responses = null, bool? Statements = null, bool? Members = null, bool? Comments = null, bool? Proposals = null,
    bool? TagNew = null, bool? TagSeimas = null);

/// <summary>What one run of the follow job did: events recorded, events sent, emails written to the outbox.</summary>
public sealed record FollowRunOutcome(int Recorded, int Sent, int Emails);

/// <summary>
/// Following bills, MPs (design 8.11.2) and organisations (design 8.14.14). Every operation is the person's own: nothing here answers who follows what,
/// and nothing is combined with sides or invitations.
/// </summary>
public interface IFollows
{
    Task<MyFollows> MineAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Whether the person follows one thing (the follow button, design 8.11.2): <paramref name="kind"/> is a
    /// <see cref="FollowKinds"/> value, <paramref name="key"/> the bill's number, the MP's or the organisation's profile slug,
    /// the member's public profile id or the tag, as the follow operations take them; an unknown thing is not followed, an unknown kind is
    /// <c>not-found</c>. Their own only.
    /// </summary>
    Task<Lt2.SharedKernel.Result<bool>> IsFollowingAsync(Guid userId, string kind, string key, CancellationToken cancellationToken);

    /// <summary>
    /// The bills the person follows, in one read (design 8.7, the front page), each with the moment after which its texts can be new to
    /// them (design 8.11.8); their own only.
    /// </summary>
    Task<IReadOnlyDictionary<string, DateTimeOffset>> FollowedBillsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// The person has nothing new on a bill they follow (design 8.11.8): only what is written after <paramref name="at"/>, when they opened its
    /// page, can be. Never an earlier moment than the one kept; nothing for a bill they do not follow.
    /// </summary>
    Task SeenBillAsync(Guid userId, string number, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>
    /// Follows a bill: <c>bill.not-found</c>, <c>member.required</c>; following again changes nothing. Also used by the host
    /// when a person takes a first side on the bill (design 8.11.2); the follow holds nothing about the side.
    /// </summary>
    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> FollowBillAsync(Guid userId, string number, CancellationToken cancellationToken);


    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> UnfollowBillAsync(Guid userId, string number, CancellationToken cancellationToken);

    /// <summary>
    /// Stops following the given bills at once (design 8.11.2, "Nebesekti visų baigtų": the host passes the followed bills the
    /// Seimas has finished); a bill not followed is skipped. Answers how many follows ended. Their own only.
    /// </summary>
    Task<int> UnfollowBillsAsync(Guid userId, IReadOnlyCollection<string> numbers, CancellationToken cancellationToken);

    /// <summary>Follows an MP by profile slug: <c>mp.not-found</c>, <c>member.required</c>.</summary>
    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> FollowMpAsync(Guid userId, string slug, CancellationToken cancellationToken);

    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> UnfollowMpAsync(Guid userId, string slug, CancellationToken cancellationToken);

    /// <summary>
    /// Follows an active organisation by its profile slug (design 8.14.14, stage B): <c>organisation.not-found</c> (unknown,
    /// blocked or closed), <c>member.required</c>.
    /// </summary>
    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> FollowOrganisationAsync(Guid userId, string slug, CancellationToken cancellationToken);

    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> UnfollowOrganisationAsync(Guid userId, string slug, CancellationToken cancellationToken);

    /// <summary>
    /// Follows a member's public profile by its id (design 8.25.5): <c>member.not-found</c> for an id that is not public now
    /// (the same answer whether it never existed, was switched off or is the person's own), <c>member.required</c>.
    /// </summary>
    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> FollowMemberAsync(Guid userId, string profileId, CancellationToken cancellationToken);

    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> UnfollowMemberAsync(Guid userId, string profileId, CancellationToken cancellationToken);

    /// <summary>The tags the person follows, and what they can choose from (design 8.11.9). The suggestions are worked out when asked, and not kept.</summary>
    Task<MyTags> TagsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Follows a tag of the bills, typed with or without "#" (design 8.11.9): <c>tag.unknown</c> when no bill shown has it, <c>member.required</c>.</summary>
    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> FollowTagAsync(Guid userId, string tag, CancellationToken cancellationToken);

    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> UnfollowTagAsync(Guid userId, string tag, CancellationToken cancellationToken);

    Task<NoticeSettings> NoticesAsync(Guid userId, CancellationToken cancellationToken);

    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> ChangeNoticesAsync(Guid userId, NoticeChange change, CancellationToken cancellationToken);

    /// <summary>How often the person's emails come (design 8.24): <c>immediate</c> (also with no choice made), <c>daily</c> or <c>weekly</c>.</summary>
    Task<string> FrequencyAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Changes how often the person's emails come (design 8.24): <c>notices.frequency-invalid</c>, <c>member.required</c>.
    /// Audited without the choice; <paramref name="ipHash"/> is the request's hashed address.
    /// </summary>
    Task<Lt2.SharedKernel.Result<Lt2.SharedKernel.Unit>> SetFrequencyAsync(Guid userId, string frequency, string? ipHash, CancellationToken cancellationToken);

    /// <summary>
    /// The stop link of every email in the member's rhythm (design 8.24.1): for the account whose token it is, every email switch
    /// is turned off (the follows stay), audited as <c>notices.stopped-by-link</c> without detail. Whoever holds the link may use
    /// it, so it needs no session. An unknown or malformed token changes nothing, and nothing tells the caller which it was.
    /// </summary>
    Task StopByLinkAsync(string? token, string? ipHash, CancellationToken cancellationToken);

    /// <summary>
    /// The worker job (every 15 minutes): records new planned dates and stage votes of followed bills, and statements of
    /// followed organisations that became public, and emails the followers by the rules of design 8.11.2 and 8.14.14,
    /// through the outbox.
    /// </summary>
    Task<FollowRunOutcome> RunAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Daily housekeeping (design 8.24, the designer's proposal in section 12): deletes the follow job's records that no pass
    /// can still need: events first seen more than <c>FollowRules.EventRetention</c> ago (a planned date only once it is past,
    /// so a date still current is never recorded and told again), and the made daily and weekly passes as old. Returns the rows
    /// deleted.
    /// </summary>
    Task<int> PurgeEventsAsync(DateTimeOffset now, CancellationToken cancellationToken);
}