using Lt2.Notifications.Outbox;
using Lt2.SharedKernel;
using Lt2.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Lt2.Notifications.Infrastructure;

/// <summary>The Notifications module's tables, all in schema <c>notify</c>.</summary>
internal sealed class NotificationsDb(DbContextOptions<NotificationsDb> options) : DbContext(options)
{
    public DbSet<OutboxRow> Outbox => Set<OutboxRow>();

    /// <summary>One row per email sent, by stream, for the streams' daily ceilings (design 8.19.3); purged after two days.</summary>
    public DbSet<StreamSend> StreamSends => Set<StreamSend>();

    /// <summary>Per stream, the mailbox refusals in a row since its last successful send (design 8.19.6).</summary>
    public DbSet<MailboxRefusalRun> MailboxRefusalRuns => Set<MailboxRefusalRun>();

    /// <summary>When each thing that must happen again and again last did (design 9.4).</summary>
    public DbSet<Alerts.Pulse> Pulses => Set<Alerts.Pulse>();

    /// <summary>What each alert says now (design 9.4).</summary>
    public DbSet<Alerts.Alert> Alerts => Set<Alerts.Alert>();

    /// <summary>Who gets which alerts (design 9.4).</summary>
    public DbSet<Alerts.AlertReceiver> AlertReceivers => Set<Alerts.AlertReceiver>();

    public DbSet<Digests.DigestRun> DigestRuns => Set<Digests.DigestRun>();

    public DbSet<Digests.DigestItem> DigestItems => Set<Digests.DigestItem>();

    public DbSet<Digests.DigestDelivery> DigestDeliveries => Set<Digests.DigestDelivery>();

    public DbSet<Digests.DigestChoice> DigestChoices => Set<Digests.DigestChoice>();

    public DbSet<Digests.OfficeCopy> OfficeCopies => Set<Digests.OfficeCopy>();

    public DbSet<Digests.MpEmailPref> MpEmailPrefs => Set<Digests.MpEmailPref>();

    public DbSet<Digests.MpMailToken> MpMailTokens => Set<Digests.MpMailToken>();

    public DbSet<Digests.IntroductionLetter> IntroductionLetters => Set<Digests.IntroductionLetter>();

    public DbSet<Digests.Suppression> Suppressions => Set<Digests.Suppression>();

    public DbSet<Lt2.Notifications.Follows.Follow> Follows => Set<Lt2.Notifications.Follows.Follow>();

    public DbSet<Lt2.Notifications.Follows.NoticeSetting> NoticeSettings => Set<Lt2.Notifications.Follows.NoticeSetting>();

    public DbSet<Lt2.Notifications.Follows.BillEvent> BillEvents => Set<Lt2.Notifications.Follows.BillEvent>();

    /// <summary>The members' stop links, by their hash (design 8.24.1).</summary>
    public DbSet<Lt2.Notifications.Follows.NewsSeen> NewsSeen => Set<Lt2.Notifications.Follows.NewsSeen>();

    public DbSet<Lt2.Notifications.Follows.HiddenSuggestion> HiddenSuggestions => Set<Lt2.Notifications.Follows.HiddenSuggestion>();

    public DbSet<Lt2.Notifications.Follows.MemberMailToken> MemberMailTokens => Set<Lt2.Notifications.Follows.MemberMailToken>();

    /// <summary>The daily and weekly emails made, one row per period (design 8.24): never two for one day or one week.</summary>
    public DbSet<Rhythm.RhythmPassMade> RhythmPasses => Set<Rhythm.RhythmPassMade>();

    /// <summary>The browsers members turned phone notifications on in (design 8.34).</summary>
    public DbSet<Push.PushDevice> PushDevices => Set<Push.PushDevice>();

    public DbSet<Push.PushMessage> PushMessages => Set<Push.PushMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(NotificationsModule.Schema);
        modelBuilder.Entity<OutboxRow>(b =>
        {
            b.ToTable("outbox");
            b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasMaxLength(100);
            b.Property(x => x.Payload).HasColumnType("jsonb");
            b.HasIndex(x => x.DueAt).HasFilter("failed_at IS NULL");
            b.HasIndex(x => x.ClaimedUntil).HasFilter("claimed_until IS NOT NULL");
            b.Property(x => x.AboutMembers).HasDefaultValueSql("'{}'::text[]");
            b.HasIndex(x => x.Recipient);
            b.HasIndex(x => x.ReplaceKey).HasFilter("replace_key IS NOT NULL");
            b.HasIndex(x => x.UsefulUntil).HasFilter("useful_until IS NOT NULL AND failed_at IS NULL");
            b.HasIndex(x => x.AboutMembers).HasMethod("gin");
        });
        modelBuilder.Entity<StreamSend>(b =>
        {
            b.ToTable("stream_send");
            b.HasKey(x => x.Id);
            b.Property(x => x.Stream).HasMaxLength(20);
            b.HasIndex(x => new { x.Stream, x.SentAt });
        });
        modelBuilder.Entity<MailboxRefusalRun>(b =>
        {
            b.ToTable("mailbox_refusal_run");
            b.HasKey(x => x.Stream);
            b.Property(x => x.Stream).HasMaxLength(20);
        });
        modelBuilder.Entity<Alerts.Pulse>(b =>
        {
            b.ToTable("pulse");
            b.HasKey(x => x.Name);
            b.Property(x => x.Name).HasMaxLength(40);
        });
        modelBuilder.Entity<Alerts.Alert>(b =>
        {
            b.ToTable("alert");
            b.HasKey(x => x.Kind);
            b.Property(x => x.Kind).HasMaxLength(40);
            b.Property(x => x.State).HasMaxLength(20);
            b.Property(x => x.Detail).HasMaxLength(500);
        });
        modelBuilder.Entity<Alerts.AlertReceiver>(b =>
        {
            b.ToTable("alert_receiver");
            b.HasKey(x => x.UserId);
            b.Property(x => x.UserId).ValueGeneratedNever();
        });
        modelBuilder.Entity<Digests.DigestRun>(b =>
        {
            b.ToTable("digest_run");
            b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasMaxLength(20);
            b.Property(x => x.Status).HasMaxLength(20);
            b.Property(x => x.Statement).HasMaxLength(StaffStatements.MaxLength);
            b.HasIndex(x => x.RunDate);
            b.HasIndex(x => x.DueAt).HasFilter("status = 'prepared'");
        });

        // Design 8.19.2 (owner, 2026-11-17): the arguments chosen for a prepared summary, kept apart from hides.
        modelBuilder.Entity<Digests.DigestChoice>(b =>
        {
            b.ToTable("digest_choice");
            b.HasKey(x => new { x.RunId, x.ReasonId });
            b.Property(x => x.Side).HasMaxLength(16);
            b.HasIndex(x => new { x.RunId, x.RecordId });
            b.HasOne<Digests.DigestRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<Digests.DigestItem>(b =>
        {
            b.ToTable("digest_item");
            b.HasKey(x => x.Id);
            b.Property(x => x.BillNumber).HasMaxLength(40);
            b.Property(x => x.PlainTitle).HasMaxLength(90);
            b.Property(x => x.Stage).HasMaxLength(16);
            b.Property(x => x.Reasons).HasColumnType("jsonb");
            b.Property(x => x.Organisations).HasColumnType("jsonb");
            b.Property(x => x.Proposals).HasColumnType("jsonb");
            b.HasIndex(x => x.RunId);
            b.HasIndex(x => x.RecordId);
            b.HasOne<Digests.DigestRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<Digests.DigestDelivery>(b =>
        {
            b.ToTable("digest_delivery");
            b.HasKey(x => new { x.RunId, x.MpSlug, x.Recipient, x.OfficeUserId });
            b.HasIndex(x => x.OfficeUserId).HasFilter("recipient = 'office'");
            b.Property(x => x.MpSlug).HasMaxLength(200);
            b.Property(x => x.Recipient).HasMaxLength(10).HasDefaultValue(Digests.Recipients.Official);
            b.Property(x => x.Status).HasMaxLength(20);
            b.Property(x => x.PartyNumbers).HasColumnType("jsonb");
            b.HasIndex(x => new { x.SeimasPersonId, x.Status });
            b.HasOne<Digests.DigestRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
        });

        // Design 8.19.4 to 8.19.6: the MPs' choices, their links, the introduction letter and the suppression list.
        modelBuilder.Entity<Digests.MpEmailPref>(b =>
        {
            b.ToTable("mp_email_pref");
            b.HasKey(x => x.SeimasPersonId);
            b.Property(x => x.SeimasPersonId).ValueGeneratedNever();
            b.Property(x => x.Frequency).HasMaxLength(16);
            b.Property(x => x.ExtraAddress).HasMaxLength(254);
        });
        modelBuilder.Entity<Digests.OfficeCopy>(b =>
        {
            b.ToTable("office_copy");
            b.HasKey(x => new { x.UserId, x.SeimasPersonId });
            b.Property(x => x.Frequency).HasMaxLength(16);
            b.Property(x => x.StopTokenHash).HasMaxLength(64);
            b.HasIndex(x => x.StopTokenHash).IsUnique();
            b.HasIndex(x => x.SeimasPersonId);
        });
        modelBuilder.Entity<Digests.MpMailToken>(b =>
        {
            b.ToTable("mp_mail_token");
            b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasMaxLength(16);
            b.Property(x => x.TokenHash).HasMaxLength(64);
            b.HasIndex(x => x.TokenHash).IsUnique();
            b.HasIndex(x => new { x.SeimasPersonId, x.Kind });
        });
        modelBuilder.Entity<Digests.IntroductionLetter>(b =>
        {
            b.ToTable("introduction_letter");
            b.HasKey(x => x.Version);
            b.Property(x => x.Version).ValueGeneratedNever();
            b.Property(x => x.Subject).HasMaxLength(200);
            b.Property(x => x.Text).HasMaxLength(10000);
            b.Property(x => x.SignerName).HasMaxLength(200);
            b.Property(x => x.SignerRole).HasMaxLength(200);
        });
        modelBuilder.Entity<Digests.Suppression>(b =>
        {
            b.ToTable("suppression");
            b.HasKey(x => x.Id);
            b.Property(x => x.AddressHash).HasMaxLength(64);
            b.Property(x => x.Reason).HasMaxLength(16);
            b.Property(x => x.Statement).HasMaxLength(StaffStatements.MaxLength);
            b.HasIndex(x => x.AddressHash).IsUnique();
        });

        // Design 5.4, 8.11.2: follows (private), the follow-email switches, and the events followers are told about.
        modelBuilder.Entity<Lt2.Notifications.Follows.Follow>(b =>
        {
            b.ToTable("follow");
            b.HasKey(x => new { x.UserId, x.Kind, x.Key });
            b.Property(x => x.Kind).HasMaxLength(16);
            b.Property(x => x.Key).HasMaxLength(40);
            b.HasIndex(x => new { x.Kind, x.Key });
        });
        modelBuilder.Entity<Lt2.Notifications.Follows.NoticeSetting>(b =>
        {
            b.ToTable("notice_setting");
            b.HasKey(x => x.UserId);

            // Design 8.24: how often the emails come; a row made before the choice existed is "Iš karto".
            b.Property(x => x.Frequency).HasMaxLength(16).HasDefaultValue(Rhythm.Frequencies.Immediate);
            b.Property(x => x.PreviousFrequency).HasMaxLength(16);
        });
        modelBuilder.Entity<Lt2.Notifications.Follows.BillEvent>(b =>
        {
            b.ToTable("bill_event");
            b.HasKey(x => new { x.BillNumber, x.Kind, x.Key });
            b.Property(x => x.BillNumber).HasMaxLength(40);
            b.Property(x => x.Kind).HasMaxLength(10);
            b.Property(x => x.Key).HasMaxLength(40);
            b.Property(x => x.Outcome).HasMaxLength(20);
            b.HasIndex(x => x.Outcome).HasFilter("outcome = 'waiting'");

            // Each pass reads one kind's events by when they were first seen, and the comments' notice the latest of its kind.
            b.HasIndex(x => new { x.Kind, x.FirstSeen });
        });
        modelBuilder.Entity<Lt2.Notifications.Follows.MemberMailToken>(b =>
        {
            b.ToTable("member_mail_token");
            b.HasKey(x => x.UserId);
            b.Property(x => x.TokenHash).HasMaxLength(64);
            b.HasIndex(x => x.TokenHash).IsUnique();
        });
        modelBuilder.Entity<Lt2.Notifications.Follows.NewsSeen>(b =>
        {
            b.ToTable("news_seen");
            b.HasKey(x => new { x.UserId, x.Code });
            b.HasIndex(x => x.SeenAt);
        });
        modelBuilder.Entity<Lt2.Notifications.Follows.HiddenSuggestion>(b =>
        {
            b.ToTable("hidden_suggestion");
            b.HasKey(x => new { x.UserId, x.BillNumber });
            b.Property(x => x.BillNumber).HasMaxLength(40);
        });
        modelBuilder.Entity<Rhythm.RhythmPassMade>(b =>
        {
            b.ToTable("rhythm_pass");
            b.HasKey(x => new { x.Pass, x.Period });
            b.Property(x => x.Pass).HasMaxLength(10);
        });

        // Design 8.34: phone notifications, the devices and what waits to go to them.
        modelBuilder.Entity<Push.PushDevice>(b =>
        {
            b.ToTable("push_device");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasMaxLength(64);
            b.Property(x => x.Endpoint).HasMaxLength(Push.PushRules.MaxEndpointLength);
            b.Property(x => x.Service).HasMaxLength(16);
            b.HasIndex(x => x.UserId);
        });
        modelBuilder.Entity<Push.PushMessage>(b =>
        {
            b.ToTable("push_message");
            b.HasKey(x => x.Id);
            b.Property(x => x.Kinds).HasDefaultValueSql("'{}'::text[]");
            b.Property(x => x.AboutMembers).HasDefaultValueSql("'{}'::text[]");
            b.HasIndex(x => x.DueAt);
            b.HasOne<Push.PushDevice>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> only.</summary>
internal sealed class NotificationsDbDesignTimeFactory : IDesignTimeDbContextFactory<NotificationsDb>
{
    public NotificationsDb CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<NotificationsDb>();
        builder.UseLt2Npgsql("Host=localhost;Database=lt2_design", NotificationsModule.Schema);
        return new NotificationsDb(builder.Options);
    }
}

internal sealed class NotificationsModuleDatabase : IModuleDatabase
{
    public string Module => "Notifications";

    public IReadOnlyList<string> Schemas => [NotificationsModule.Schema];

    public async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var builder = new DbContextOptionsBuilder<NotificationsDb>();
        builder.UseLt2Npgsql(connectionString, NotificationsModule.Schema);
        await using var db = new NotificationsDb(builder.Options);
        await db.Database.MigrateAsync(cancellationToken);
    }
}
