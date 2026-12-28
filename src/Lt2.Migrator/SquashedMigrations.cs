using Lt2.SharedKernel.Persistence;
using Npgsql;

namespace Lt2.Migrator;

/// <summary>
/// The modules' migrations up to 2026-12-28 are one <c>Initial</c> per module. A database that already has all the old ones
/// (the trial's, a developer's) has the tables that <c>Initial</c> makes, so its history is rewritten to say so and nothing is
/// created again. Any other old history is refused: one that stopped earlier, one with a gap before its newest migration, and
/// one with a migration of a branch that was never merged. This class goes once no such database is left.
/// </summary>
public static class SquashedMigrations
{
    private const string LastCommitWithTheOldOnes = "9fda49d3";

    /// <summary>Each schema's one migration and all the old ones it replaced, in their order.</summary>
    public static IReadOnlyList<(string Schema, string Initial, IReadOnlyList<string> Old)> Modules { get; } =
    [
        ("identity", "20261228185740_Initial",
        [
            "20261112101841_Initial", "20261112165515_PendingAccounts", "20261112170720_StaffPasskeys",
            "20261112234353_PartySupport", "20261113054633_PersonalInvitations", "20261113062136_Feedback",
            "20261114163535_OrganisationInvitations", "20261115020107_OnePersonalCode", "20261115210414_MpLinks",
            "20261116020500_KnownDevices", "20261116185628_PublicProfiles", "20261119193058_EmailChange",
            "20261119211922_AccountLock", "20261119212042_BotCheck", "20261119215836_LockStatement",
            "20261201213830_Pledges", "20261202095117_PledgeReminders", "20261202103841_Supporters",
            "20261205205315_PledgePayments", "20261205211841_PledgesWithoutBankDetails",
            "20261205214554_PledgePayLinkAndGifts", "20261206075107_PledgeReceivedEntries",
            "20261214211251_PasskeyProofAndRestore", "20261224095554_PersonConfirmation",
            "20261224172904_PledgeEstimate", "20261224223704_LevelWorkedOut",
        ]),
        ("notify", "20261228185746_Initial",
        [
            "20261112101845_Initial", "20261112234651_Digests", "20261113221044_Follows",
            "20261114164116_OrganisationFollows", "20261115051824_DigestItemRecordId", "20261116000148_MpSending",
            "20261116021439_ResponsesNotice", "20261116185634_MemberFollows", "20261116190746_EmailRhythm",
            "20261116191305_CommentsNotice", "20261116223512_RhythmPassAndEventIndex",
            "20261117182848_MemberStopLink", "20261117185938_ReviewedSummaries", "20261117190813_FollowLastSeen",
            "20261117194503_OfficeCopies", "20261119211839_StreamSend", "20261119221007_DigestReasonCounts",
            "20261120150429_DigestItemOrganisations", "20261129120000_OutboxClaim",
            "20261129224449_OutboxRecipientAndMembers", "20261204073037_DigestCommittees",
            "20261214211849_MailboxRefusalRun", "20261223063640_DigestProposals", "20261224095600_DigestConfirmed",
            "20261226194758_OutboxReplaceKey", "20261227014007_ProposalNews", "20261227084248_Alerts",
            "20261227091705_PhoneNotices", "20261227180441_OutboxUsefulUntil", "20261228153646_PushDeviceRefused",
        ]),
        ("parliament", "20261228185754_Initial",
        [
            "20261112101853_Initial", "20261112194030_ParliamentModel", "20261112233437_PlannedItems",
            "20261120150337_VoteClassificationOverride", "20261125140517_AgendaEntry",
            "20261129191724_AgendaSnapshotLastFetched", "20261201105259_VoteBill",
            "20261201124259_SittingPlannedTimes", "20261201153413_AgendaPositions", "20261201190538_DebateSpeeches",
            "20261203135639_ImportChanges", "20261204054148_Committees", "20261214214031_BillProposals",
            "20261216155918_LegalActs", "20261221154015_AgendaEntryBySystem", "20261221193202_ReadingProblem",
            "20261221200215_ConclusionReading", "20261221203624_DebateSummaryReading",
            "20261221210117_CommitteeAgendasFromOpenData", "20261222105000_LegalActPublishedReadAt",
            "20261222111952_DebateReplies", "20261222113854_BillOutcomes", "20261223063637_ProposalDescriptions",
            "20261223094646_ConclusionOpinions", "20261223195358_ReviewedLookUps",
            "20261227012322_ProposalWithdrawnAt",
        ]),
        ("appeals", "20261228185734_Initial",
        [
            "20261112101857_Initial", "20261112223500_AppealsModel", "20261112232955_ClosingCounts",
            "20261112233759_DateFlags", "20261113050805_WritingRestrictions", "20261113111134_ProposalsPerBill",
            "20261113112139_DescriptionChanges", "20261113220257_AppealRequestsAndModeratorAppeals",
            "20261114060818_OneRecordPerBill", "20261114072815_DescriptionSummaries", "20261114153748_Organisations",
            "20261114163820_OrganisationFollows", "20261115000901_DailyStatComputedAt",
            "20261115051812_BillRecordNames", "20261115221021_MpResponses", "20261116021107_ResponseAnnouncedAt",
            "20261116095658_ReasonTextAnyLength", "20261116103136_MemberTextsAnyLength",
            "20261116185631_ReasonFirstPublic", "20261116190137_Comments", "20261117104715_FlagProposedDate",
            "20261117192759_LastActivity", "20261117210205_TextEdits", "20261119182404_DropInitiator",
            "20261119193944_RecordClosedReason", "20261120150425_OrganisationKeptOutOfSummaries",
            "20261123235712_AutomaticBillRejection", "20261124211753_PlainTitle", "20261124213853_BillCard",
            "20261124222348_BillCardFoldedStems", "20261125143741_DescriptionLonger", "20261126075507_QueueKept",
            "20261127061510_DescriptionAsks", "20261128212848_PositionCountIndexes",
            "20261129185414_EndorsementUserIndex", "20261129220846_BillRecordStatusCheck",
            "20261216203904_DescriptionChecks", "20261222112224_RejectionHandledAt",
            "20261222124720_DescriptionCheckAttempts", "20261222142713_BroadInterest",
            "20261222234037_DescriptionCheckAsksPerDay", "20261223001148_ProposalSupport",
            "20261223201348_ProposalMention", "20261223222901_ProposalMentions", "20261224095557_ConfirmedPersons",
        ]),
    ];

    /// <summary>
    /// Refuses a database this version cannot continue from, and writes nothing. The migrator asks before its first change, so a
    /// refused upgrade leaves the roles, their passwords, the grants and the schemas as they were.
    /// </summary>
    public static async Task CheckAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        foreach (var (schema, initial, old) in Modules)
        {
            IsToBeRewritten(schema, initial, old, await AppliedAsync(connection, TableOf(schema), cancellationToken));
        }
    }

    /// <summary>Returns the schemas whose history was rewritten: none on an empty database and on every later run.</summary>
    public static async Task<IReadOnlyList<string>> AdoptAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var adopted = new List<string>();
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        foreach (var (schema, initial, old) in Modules)
        {
            var table = TableOf(schema);
            if (!IsToBeRewritten(schema, initial, old, await AppliedAsync(connection, table, cancellationToken)))
            {
                continue;
            }

            await using var rewrite = new NpgsqlCommand(
                $"""
                INSERT INTO {table} (migration_id, product_version) SELECT @initial, product_version FROM {table} WHERE migration_id = @last;
                DELETE FROM {table} WHERE migration_id <> @initial;
                """,
                connection,
                transaction);
            rewrite.Parameters.AddWithValue("initial", initial);
            rewrite.Parameters.AddWithValue("last", old[^1]);
            await rewrite.ExecuteNonQueryAsync(cancellationToken);
            adopted.Add(schema);
        }

        await transaction.CommitAsync(cancellationToken);
        return adopted;
    }

    /// <summary>Whether a schema has exactly the old migrations; false when it has none or the new one; anything else is refused.</summary>
    private static bool IsToBeRewritten(string schema, string initial, IReadOnlyList<string> old, HashSet<string> applied)
    {
        if (applied.Count == 0 || applied.Contains(initial))
        {
            return false;
        }

        var missing = old.Where(id => !applied.Contains(id)).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"The {schema} schema lacks {missing.Count} of the {old.Count} migrations this version continues from, the first {missing[0]}. Nothing was changed. Run the migrator of commit {LastCommitWithTheOldOnes} first, or start with an empty database.");
        }

        var unknown = applied.Except(old, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return unknown.Count == 0
            ? true
            : throw new InvalidOperationException(
                $"The {schema} schema has migrations this version does not know: {string.Join(", ", unknown)}. Nothing was changed. Start with an empty database.");
    }

    private static string TableOf(string schema) => $"{schema}.{Lt2Npgsql.MigrationsHistoryTable}";

    private static async Task<HashSet<string>> AppliedAsync(NpgsqlConnection connection, string table, CancellationToken cancellationToken)
    {
        await using (var exists = new NpgsqlCommand("SELECT to_regclass(@table) IS NOT NULL", connection))
        {
            exists.Parameters.AddWithValue("table", table);
            if (await exists.ExecuteScalarAsync(cancellationToken) is not true)
            {
                return [];
            }
        }

        var applied = new HashSet<string>(StringComparer.Ordinal);
        await using var read = new NpgsqlCommand($"SELECT migration_id FROM {table}", connection);
        await using var rows = await read.ExecuteReaderAsync(cancellationToken);
        while (await rows.ReadAsync(cancellationToken))
        {
            applied.Add(rows.GetString(0));
        }

        return applied;
    }
}
