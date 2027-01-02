using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Conclusions;
using Lt2.SharedKernel;
using Lt2.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Lt2.Parliament.Infrastructure;

/// <summary>The Parliament module's tables, all in schema <c>parliament</c> (design 5.1).</summary>
internal sealed class ParliamentDb(DbContextOptions<ParliamentDb> options) : DbContext(options)
{
    public DbSet<Term> Terms => Set<Term>();

    public DbSet<Session> Sessions => Set<Session>();

    public DbSet<Sitting> Sittings => Set<Sitting>();

    public DbSet<Person> People => Set<Person>();

    public DbSet<Mandate> Mandates => Set<Mandate>();

    public DbSet<Body> Bodies => Set<Body>();

    public DbSet<Membership> Memberships => Set<Membership>();

    public DbSet<Contact> Contacts => Set<Contact>();

    public DbSet<Bill> Bills => Set<Bill>();

    public DbSet<AgendaItem> AgendaItems => Set<AgendaItem>();

    public DbSet<Vote> Votes => Set<Vote>();

    public DbSet<VoteBill> VoteBills => Set<VoteBill>();

    public DbSet<Ballot> Ballots => Set<Ballot>();

    public DbSet<Speech> Speeches => Set<Speech>();

    public DbSet<Debate> Debates => Set<Debate>();

    public DbSet<DebateSpeaker> DebateSpeakers => Set<DebateSpeaker>();

    public DbSet<FactionPositionRow> FactionPositions => Set<FactionPositionRow>();

    public DbSet<MpStat> MpStats => Set<MpStat>();

    public DbSet<ImportRun> ImportRuns => Set<ImportRun>();

    public DbSet<ImportChange> ImportChanges => Set<ImportChange>();

    public DbSet<Import.Agenda.PlannedItem> PlannedItems => Set<Import.Agenda.PlannedItem>();

    public DbSet<Import.Agenda.AgendaSnapshot> AgendaSnapshots => Set<Import.Agenda.AgendaSnapshot>();

    public DbSet<ReadingProblem> ReadingProblems => Set<ReadingProblem>();

    public DbSet<ConclusionDocument> ConclusionDocuments => Set<ConclusionDocument>();

    public DbSet<ConclusionOpinion> ConclusionOpinions => Set<ConclusionOpinion>();

    public DbSet<DebateAttempt> DebateAttempts => Set<DebateAttempt>();

    public DbSet<AgendaEntry> AgendaEntries => Set<AgendaEntry>();

    public DbSet<CommitteeSitting> CommitteeSittings => Set<CommitteeSitting>();

    public DbSet<BillProposal> BillProposals => Set<BillProposal>();

    public DbSet<BillProposalAuthor> BillProposalAuthors => Set<BillProposalAuthor>();

    public DbSet<BillInitiator> BillInitiators => Set<BillInitiator>();

    public DbSet<ProposalDescription> ProposalDescriptions => Set<ProposalDescription>();

    public DbSet<ProposalAttempt> ProposalAttempts => Set<ProposalAttempt>();

    public DbSet<BillOutcome> BillOutcomes => Set<BillOutcome>();

    public DbSet<LegalAct> LegalActs => Set<LegalAct>();

    public DbSet<PastCommitteeSitting> PastCommitteeSittings => Set<PastCommitteeSitting>();

    public DbSet<BillCommittee> BillCommittees => Set<BillCommittee>();

    public DbSet<CommitteeItem> CommitteeItems => Set<CommitteeItem>();

    public DbSet<CommitteeEntry> CommitteeEntries => Set<CommitteeEntry>();

    public DbSet<CommitteeConclusion> CommitteeConclusions => Set<CommitteeConclusion>();

    public DbSet<RawDocument> RawDocuments => Set<RawDocument>();

    public DbSet<FetchState> FetchStates => Set<FetchState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(ParliamentModule.Schema);

        modelBuilder.Entity<Import.Agenda.PlannedItem>(e =>
        {
            e.ToTable("planned_item");
            e.HasKey(p => p.Id);
            e.Property(p => p.BillNumber).HasMaxLength(40);
            e.Property(p => p.Stage).HasMaxLength(16);
            e.Property(p => p.Source).HasMaxLength(16);
            e.Property(p => p.Note).HasMaxLength(1000);
            e.HasIndex(p => new { p.BillNumber, p.GoneAt });
        });

        modelBuilder.Entity<Import.Agenda.AgendaSnapshot>(e =>
        {
            e.ToTable("agenda_snapshot");
            e.HasKey(s => s.Id);
            e.HasIndex(s => s.LastFetchedAt);
            e.HasIndex(s => s.Synthetic).HasFilter("synthetic");
        });

        modelBuilder.Entity<DebateAttempt>(e =>
        {
            e.ToTable("debate_attempt");
            e.HasKey(x => x.AgendaItemId);
            e.Property(x => x.AgendaItemId).ValueGeneratedNever();
            e.Property(x => x.Outcome).HasMaxLength(16);
            e.HasIndex(x => x.TriedAt);
        });

        modelBuilder.Entity<ConclusionDocument>(e =>
        {
            e.ToTable("conclusion_document");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(32);
            e.Property(x => x.BillNumber).HasMaxLength(40);
            e.Property(x => x.Status).HasMaxLength(16);
            e.Property(x => x.Problem).HasMaxLength(32);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.BillNumber);
        });

        modelBuilder.Entity<ConclusionOpinion>(e =>
        {
            e.ToTable("conclusion_opinion");
            e.HasKey(x => new { x.DocumentId, x.Position });
            e.Property(x => x.DocumentId).HasMaxLength(32);
            e.Property(x => x.Makers).HasMaxLength(ConclusionOpinionParser.MakersMaxLength);
            e.Property(x => x.Part).HasMaxLength(ConclusionOpinionParser.PartMaxLength);
            e.Property(x => x.Opinion).HasMaxLength(16);
            e.HasOne<ConclusionDocument>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ReadingProblem>(e =>
        {
            e.ToTable("reading_problem");
            e.HasKey(x => x.Id);
            e.Property(x => x.Source).HasMaxLength(32);
            e.Property(x => x.Address).HasMaxLength(AgendaEntryRules.SourceMaxLength);
            e.Property(x => x.Code).HasMaxLength(32);
            e.Property(x => x.Detail).HasMaxLength(ImportRunProblems.DetailMaxLength);
            e.HasIndex(x => x.FirstAt);
            e.HasIndex(x => x.LastAt);
        });

        modelBuilder.Entity<AgendaEntry>(e =>
        {
            e.ToTable("agenda_entry");
            e.HasKey(x => x.Id);
            e.Property(x => x.SourceUrl).HasMaxLength(AgendaEntryRules.SourceMaxLength);
            e.HasIndex(x => new { x.PlannedDate, x.EnteredAt });
        });

        modelBuilder.Entity<Term>(e =>
        {
            e.ToTable("term");
            e.Property(x => x.Id).ValueGeneratedNever();
        });
        modelBuilder.Entity<Session>(e =>
        {
            e.ToTable("session");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasOne<Term>().WithMany().HasForeignKey(x => x.TermId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Sitting>(e =>
        {
            e.ToTable("sitting");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.StenogramUrl).HasMaxLength(500);
            e.HasOne<Session>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.StartsAt);
        });
        modelBuilder.Entity<Person>(e =>
        {
            e.ToTable("person");
            e.HasIndex(x => x.SeimasPersonId).IsUnique();
            e.HasIndex(x => x.Slug).IsUnique();
        });
        modelBuilder.Entity<Mandate>(e =>
        {
            e.ToTable("mandate");
            e.HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Term>().WithMany().HasForeignKey(x => x.TermId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.PersonId, x.TermId }).IsUnique();
        });
        modelBuilder.Entity<Body>(e =>
        {
            e.ToTable("body");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.HasOne<Term>().WithMany().HasForeignKey(x => x.TermId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.TermId, x.SeimasId }).IsUnique();
            e.HasIndex(x => new { x.TermId, x.Slug }).IsUnique();
        });
        modelBuilder.Entity<Membership>(e =>
        {
            e.ToTable("membership");
            e.HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Body>().WithMany().HasForeignKey(x => x.BodyId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.PersonId, x.BodyId, x.From }).IsUnique();
        });
        modelBuilder.Entity<Contact>(e =>
        {
            e.ToTable("contact");
            e.HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.PersonId, x.Kind, x.Value }).IsUnique();
        });
        modelBuilder.Entity<Bill>(e =>
        {
            e.ToTable("bill");
            e.Property(x => x.ESeimasUrl).HasColumnName("e_seimas_url");
            e.HasIndex(x => x.Number).IsUnique();
            e.HasOne<Body>().WithMany().HasForeignKey(x => x.LeadCommitteeId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<CommitteeSitting>(e =>
        {
            e.ToTable("committee_sitting");
            e.Property(x => x.Room).HasMaxLength(CommitteeSittingRules.RoomMaxLength);
            e.Property(x => x.Title).HasMaxLength(CommitteeSittingRules.TitleMaxLength);
            e.HasOne<Body>().WithMany().HasForeignKey(x => x.BodyId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.SeimasId, x.BodyId }).IsUnique();
            e.HasIndex(x => new { x.BodyId, x.StartsAt });
            e.HasIndex(x => x.StartsAt);
        });

        modelBuilder.Entity<PastCommitteeSitting>(e =>
        {
            e.ToTable("past_committee_sitting");
            e.HasKey(x => new { x.SeimasId, x.BodyId });
            e.HasOne<Body>().WithMany().HasForeignKey(x => x.BodyId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.StartsAt).HasFilter("read_at IS NULL");
        });

        modelBuilder.Entity<BillCommittee>(e =>
        {
            e.ToTable("bill_committee");
            e.HasKey(x => new { x.BillId, x.BodyId });
            e.HasOne<Bill>().WithMany().HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Body>().WithMany().HasForeignKey(x => x.BodyId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BillProposal>(e =>
        {
            e.ToTable("bill_proposal");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Revision).HasMaxLength(ProposalRules.RevisionMaxLength);
            e.Property(x => x.Url).HasMaxLength(ProposalRules.UrlMaxLength);
            e.Property(x => x.Institution).HasMaxLength(ProposalRules.InstitutionMaxLength);
            e.HasOne<Bill>().WithMany().HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.BillId, x.RegisteredOn });
            e.HasIndex(x => x.SourceId);
        });

        modelBuilder.Entity<BillInitiator>(e =>
        {
            e.ToTable("bill_initiator", t => t.HasCheckConstraint("ck_bill_initiator_named", "(person_id IS NULL) <> (name IS NULL)"));
            e.HasKey(x => new { x.BillId, x.Position });
            e.Property(x => x.Name).HasMaxLength(BillInitiatorRules.NameMaxLength);
            e.HasOne<Bill>().WithMany().HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.PersonId);
        });

        modelBuilder.Entity<BillProposalAuthor>(e =>
        {
            e.ToTable("bill_proposal_author");
            e.HasKey(x => new { x.ProposalId, x.Position });
            e.Property(x => x.Name).HasMaxLength(ProposalRules.NameMaxLength);
            e.HasOne<BillProposal>().WithMany().HasForeignKey(x => x.ProposalId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.PersonId);
        });

        modelBuilder.Entity<ProposalDescription>(e =>
        {
            e.ToTable("proposal_description", t => t.HasCheckConstraint("ck_proposal_description_source", "source IN ('ai', 'moderator')"));
            e.HasKey(x => x.ProposalId);
            e.Property(x => x.Title).HasMaxLength(ProposalDescriptionRules.TitleMaxLength);
            e.Property(x => x.Text).HasMaxLength(ProposalDescriptionRules.TextMaxLength);
            e.Property(x => x.Source).HasMaxLength(16);
            e.HasOne<BillProposal>().WithOne().HasForeignKey<ProposalDescription>(x => x.ProposalId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProposalAttempt>(e =>
        {
            e.ToTable("proposal_attempt");
            e.HasKey(x => x.ProposalId);
            e.Property(x => x.Outcome).HasMaxLength(16);
            e.HasOne<BillProposal>().WithOne().HasForeignKey<ProposalAttempt>(x => x.ProposalId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.TriedAt);
        });

        modelBuilder.Entity<BillOutcome>(e =>
        {
            e.ToTable("bill_outcome");
            e.HasKey(x => x.BillId);
            e.Property(x => x.BillId).ValueGeneratedNever();
            e.Property(x => x.Outcome).HasMaxLength(16);
            e.Property(x => x.ActNumber).HasMaxLength(BillOutcomeRules.ActNumberMaxLength);
            e.HasOne<Bill>().WithOne().HasForeignKey<BillOutcome>(x => x.BillId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LegalAct>(e =>
        {
            e.ToTable("legal_act");
            e.Property(x => x.Id).HasMaxLength(LegalActRules.IdMaxLength).ValueGeneratedNever();
            e.Property(x => x.Number).HasMaxLength(LegalActRules.NumberMaxLength);
            e.Property(x => x.Kind).HasMaxLength(LegalActRules.KindMaxLength);
            e.Property(x => x.Title).HasMaxLength(LegalActRules.TitleMaxLength);
            e.Property(x => x.TarCode).HasMaxLength(LegalActRules.TarCodeMaxLength);
            e.Property(x => x.InForceNote).HasMaxLength(LegalActRules.NoteMaxLength);
            e.Property(x => x.Url).HasMaxLength(LegalActRules.UrlMaxLength);
            e.HasIndex(x => x.AdoptedOn);
        });

        modelBuilder.Entity<CommitteeItem>(e =>
        {
            e.ToTable("committee_item");
            e.Property(x => x.Stage).HasMaxLength(16);
            e.Property(x => x.SourceUrl).HasMaxLength(AgendaEntryRules.SourceMaxLength);
            e.HasOne<Body>().WithMany().HasForeignKey(x => x.BodyId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Bill>().WithMany().HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<CommitteeEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.BodyId, x.Day, x.GoneAt });
            e.HasIndex(x => new { x.BillId, x.GoneAt });
            e.HasIndex(x => x.Day);
        });

        modelBuilder.Entity<CommitteeEntry>(e =>
        {
            e.ToTable("committee_entry");
            e.Property(x => x.SourceUrl).HasMaxLength(AgendaEntryRules.SourceMaxLength);
            e.HasOne<Body>().WithMany().HasForeignKey(x => x.BodyId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.BodyId, x.Day, x.EnteredAt });
            e.HasIndex(x => x.EnteredAt);
        });

        modelBuilder.Entity<CommitteeConclusion>(e =>
        {
            e.ToTable("committee_conclusion");
            e.Property(x => x.Decision).HasMaxLength(16);
            e.Property(x => x.SourceUrl).HasMaxLength(AgendaEntryRules.SourceMaxLength);
            e.HasOne<Bill>().WithMany().HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Body>().WithMany().HasForeignKey(x => x.BodyId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.BillId, x.BodyId, x.Day }).IsUnique();
            e.HasIndex(x => new { x.BodyId, x.Day });
        });
        modelBuilder.Entity<AgendaItem>(e =>
        {
            e.ToTable("agenda_item");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasOne<Sitting>().WithMany().HasForeignKey(x => x.SittingId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.BillDocumentId).HasMaxLength(32);
            e.HasOne<Bill>().WithMany().HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<Vote>(e =>
        {
            e.ToTable("vote");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Stage).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.KindOverride).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.StageOverride).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.OverrideStatement).HasMaxLength(StaffStatements.MaxLength);
            e.HasOne<AgendaItem>().WithMany().HasForeignKey(x => x.AgendaItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Bill>().WithMany().HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.HeldAt);
        });
        modelBuilder.Entity<VoteBill>(e =>
        {
            e.ToTable("vote_bill");
            e.HasKey(x => new { x.VoteId, x.BillId });
            e.HasOne<Vote>().WithMany().HasForeignKey(x => x.VoteId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Bill>().WithMany().HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.BillId);
        });
        modelBuilder.Entity<Speech>(e =>
        {
            e.ToTable("speech");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.SpeakerName).HasMaxLength(200);
            e.Property(x => x.SpeakerRole).HasMaxLength(300);
            e.HasOne<AgendaItem>().WithMany().HasForeignKey(x => x.AgendaItemId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.AgendaItemId);
        });
        modelBuilder.Entity<Debate>(e =>
        {
            e.ToTable("debate");
            e.HasKey(x => x.AgendaItemId);
            e.Property(x => x.StenogramUrl).HasMaxLength(DebateRules.StenogramUrlMaxLength);
            e.Property(x => x.Source).HasMaxLength(16);
            e.HasOne<AgendaItem>().WithMany().HasForeignKey(x => x.AgendaItemId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<DebateSpeaker>(e =>
        {
            e.ToTable("debate_speaker");
            e.HasKey(x => new { x.AgendaItemId, x.SpeakerKey });
            e.Property(x => x.SpeakerKey).HasMaxLength(DebateRules.SpeakerKeyMaxLength);
            e.Property(x => x.Text).HasMaxLength(DebateRules.TextMaxLength);
            e.Property(x => x.Motive).HasMaxLength(16);
            e.Property(x => x.Reply).HasMaxLength(DebateRules.TextMaxLength);
            e.Property(x => x.RepliedBy).HasMaxLength(DebateRules.SpeakerKeyMaxLength);
            e.HasOne<Debate>().WithMany().HasForeignKey(x => x.AgendaItemId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<Ballot>(e =>
        {
            e.ToTable("ballot");
            e.HasKey(x => new { x.VoteId, x.PersonId });
            e.Property(x => x.Choice).HasConversion<string>().HasMaxLength(16);
            e.HasOne<Vote>().WithMany().HasForeignKey(x => x.VoteId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Body>().WithMany().HasForeignKey(x => x.FactionId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.PersonId);
        });
        modelBuilder.Entity<FactionPositionRow>(e =>
        {
            e.ToTable("faction_position");
            e.HasKey(x => new { x.VoteId, x.FactionLabel });
            e.Property(x => x.Position).HasConversion<string>().HasMaxLength(16);
            e.HasOne<Vote>().WithMany().HasForeignKey(x => x.VoteId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Body>().WithMany().HasForeignKey(x => x.FactionId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<MpStat>(e =>
        {
            e.ToTable("mp_stat");
            e.HasKey(x => new { x.PersonId, x.TermId });
            e.HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Term>().WithMany().HasForeignKey(x => x.TermId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ImportRun>(e =>
        {
            e.ToTable("import_run");
            e.Property(x => x.Status).HasMaxLength(16);
            e.HasIndex(x => x.StartedAt);
        });
        modelBuilder.Entity<ImportChange>(e =>
        {
            e.ToTable("import_change");
            e.Property(x => x.Kind).HasMaxLength(32);
            e.Property(x => x.Subject).HasMaxLength(64);
            e.HasIndex(x => x.ImportRunId);
            e.HasOne<ImportRun>().WithMany().HasForeignKey(x => x.ImportRunId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<RawDocument>(e =>
        {
            e.ToTable("raw_document");
            e.HasIndex(x => new { x.Request, x.Sha256 }).IsUnique();
            e.HasIndex(x => x.Synthetic).HasFilter("synthetic");
        });
        modelBuilder.Entity<FetchState>(e =>
        {
            e.ToTable("fetch_state");
            e.HasKey(x => x.Request);
        });
    }

    internal static DbContextOptions<ParliamentDb> Options(string connectionString)
    {
        var builder = new DbContextOptionsBuilder<ParliamentDb>();
        builder.UseLt2Npgsql(connectionString, ParliamentModule.Schema);
        return builder.Options;
    }
}

/// <summary>Used by <c>dotnet ef</c> only.</summary>
internal sealed class ParliamentDbDesignTimeFactory : IDesignTimeDbContextFactory<ParliamentDb>
{
    public ParliamentDb CreateDbContext(string[] args) => new(ParliamentDb.Options("Host=localhost;Database=lt2_design"));
}

internal sealed class ParliamentModuleDatabase : IModuleDatabase
{
    public string Module => "Parliament";

    public IReadOnlyList<string> Schemas => [ParliamentModule.Schema];

    public async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var db = new ParliamentDb(ParliamentDb.Options(connectionString));
        await db.Database.MigrateAsync(cancellationToken);
    }
}
