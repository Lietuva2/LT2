using System.Net.Sockets;
using System.Resources;
using Lt2.Notifications.Alerts;
using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Outbox;
using Lt2.Notifications.Templates;
using Lt2.Notifications.Transports;
using Lt2.SharedKernel;
using Lt2.SharedKernel.Http;
using Lt2.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

[assembly: NeutralResourcesLanguage("lt")]

namespace Lt2.Notifications;

/// <summary>Registration of the Notifications module: outbox, dispatcher, email transport and templates.</summary>
public static class NotificationsModule
{
    public const string Schema = "notify";

    /// <summary>Registers the outbox writer every host needs.</summary>
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // A factory as well as the scoped context: pages read summaries while other components render.
        services.AddDbContextFactory<NotificationsDb>((sp, options) =>
            options.UseLt2Npgsql(sp.GetRequiredService<NpgsqlDataSource>(), Schema), ServiceLifetime.Scoped);
        services.AddSingleton<IOutbox, OutboxWriter>();
        services.AddLocalization();

        // The site's own address for links in emails (design 5.6); empty keeps the paths.
        services.AddOptions<SiteOptions>().Bind(configuration.GetSection(SiteOptions.Section))
            .Validate(o => SiteLinks.IsValid(o.Address), "Site:Address must be empty or an https address of a host and nothing more, for example https://lietuva2.lt.")
            .ValidateOnStart();
        // Design 8.19: real sending, the MPs' choices, the introduction letter and the suppression list. The preview and the
        // email share one template; the keys and the deployment's locks are configuration (Security:MailHashKey, Demo:Allowed,
        // Email:Caught, Digest:WithoutIntroduction, which is refused at start without Email:Caught).
        MpMail.MailLocks.Check(configuration);
        services.AddSingleton<MpMailTemplates>();
        services.AddSingleton(new MpMail.MailKeys(configuration));
        services.AddScoped(sp => new MpMail.MailLocks(configuration, sp.GetRequiredService<IMpMailAddresses>()));
        services.AddScoped<MpMail.MpSender>();
        services.AddScoped<MpMail.MpMailService>();
        services.AddScoped<IMpMail>(sp => sp.GetRequiredService<MpMail.MpMailService>());
        services.AddScoped<IMpMailAdministration>(sp => sp.GetRequiredService<MpMail.MpMailService>());
        services.AddScoped<IDigests, Digests.DigestService>();

        // Design 8.19.3 (owner, 2026-11-17): Identity ends an office member's copies when the office link ends.
        services.AddSingleton<IOfficeCopiesEnd, MpMail.OfficeCopiesEnd>();
        services.AddScoped<IFollows, Follows.FollowService>();
        services.AddScoped<Follows.NewsSeenStore>();
        services.AddScoped<Follows.HiddenSuggestionStore>();
        services.AddMemoryCache();
        services.AddScoped<Follows.BillEvents>();
        services.AddScoped<Follows.ActiveBills>();
        services.AddScoped<INewsFeed, Follows.NewsFeed>();

        // Design 8.34: phone notifications, offered only where the site has its push key.
        services.AddSingleton(new Push.PushKeys(configuration));
        services.AddSingleton<Push.PushNotes>();
        services.AddScoped<IPushNotices, Push.PushService>();
        services.AddScoped<IAccountData, Push.PushAccountData>();

        // Design 8.24: the member emails that go in the person's rhythm, each declaring itself; the delivery knows none of them.
        services.AddScoped<Rhythm.NoticeDelivery>();
        services.AddScoped<Rhythm.IMemberNoticeKind, Follows.PlannedNotices>();
        services.AddScoped<Rhythm.IMemberNoticeKind, Follows.CommitteeNotices>();
        services.AddScoped<Rhythm.IMemberNoticeKind, Follows.VotedNotices>();
        services.AddScoped<Rhythm.IMemberNoticeKind, Follows.ClosedNotices>();
        services.AddScoped<Rhythm.IMemberNoticeKind, Follows.StatementNotices>();
        services.AddScoped<Rhythm.IMemberNoticeKind, Follows.ResponseNotices>();
        services.AddScoped<Rhythm.IMemberNoticeKind, Follows.MemberNotices>();
        services.AddScoped<Rhythm.IMemberNoticeKind, Follows.CommentNotices>();
        services.AddScoped<Rhythm.IMemberNoticeKind, Follows.ProposalNotices>();
        services.AddScoped<Rhythm.IMemberNoticeKind, Follows.NewProposalNotices>();
        services.AddScoped<Rhythm.IMemberNoticeKind, Follows.TagBillNotices>();
        services.AddScoped<Rhythm.ArgumentCounts>();
        services.AddScoped<IAccountData, Follows.FollowAccountData>();

        // Design 8.25, 8.11.2: following a member ends with their public profile; how many follow a thing is a number only.
        services.AddSingleton<IMemberFollowEnd, Follows.MemberFollowEnd>();
        services.AddSingleton<ITagFollows, Follows.TagFollows>();
        services.AddScoped<IFollowerCounts, Follows.FollowerCounts>();
        services.AddSingleton<IModuleDatabase, NotificationsModuleDatabase>();
        services.AddOutboxRetry();

        // Design 9.4: whether emails go, asked by the web host's /health/email.
        services.AddSingleton<IOutboxHealth, OutboxHealth>();

        // Design 9.4: who gets which alerts, chosen on the administrators' page.
        services.AddScoped<IAlertChoices, AlertChoices>();
        return services;
    }

    /// <summary>
    /// Registers <see cref="IOutboxRetry"/> and <see cref="IPulses"/> alone, for the worker's <c>jobs</c> command, which has the
    /// database and nothing else of the module (design 6.3).
    /// </summary>
    public static IServiceCollection AddOutboxRetry(this IServiceCollection services)
    {
        services.TryAddSingleton<IOutboxRetry, OutboxRetry>();
        services.TryAddSingleton<IPulses, Pulses>();
        return services;
    }

    /// <summary>Registers what only the worker needs: the dispatcher, the transport and the templates.</summary>
    public static IServiceCollection AddNotificationsDispatcher(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddLocalization();
        services.AddOptions<SmtpOptions>().Bind(configuration.GetSection(SmtpOptions.Section)).ValidateOnStart();
        services.AddOptions<OutboxOptions>().Bind(configuration.GetSection(OutboxOptions.Section))
            .Configure(o => o.MailCaught = configuration.GetValue<bool>("Email:Caught"));
        services.AddOptions<MpStreamOptions>().Bind(configuration.GetSection(MpStreamOptions.Section));
        services.AddOptions<NoticesStreamOptions>().Bind(configuration.GetSection(NoticesStreamOptions.Section));
        services.AddOptions<AlertsStreamOptions>().Bind(configuration.GetSection(AlertsStreamOptions.Section));
        services.AddSingleton<IEmailTransport, SmtpEmailTransport>();
        services.AddSingleton<SignInCodeTemplate>();
        services.AddSingleton<AccountNoticeTemplate>();
        services.AddSingleton<ModerationNoticeTemplate>();
        services.AddSingleton<ReportDecidedTemplate>();
        services.AddSingleton<WritingRestrictionTemplate>();
        services.AddSingleton<FeedbackTemplates>();
        services.AddSingleton<PledgeTemplates>();
        services.AddSingleton<OrganisationTemplates>();
        services.AddSingleton<FollowTemplates>();
        services.AddSingleton<MpTemplates>();
        services.AddSingleton<DigestReviewTemplate>();
        services.AddSingleton<EmailChangeTemplates>();

        // Every outbox kind and the template that renders it.
        services.AddEmail<SignInCodeEmail, SignInCodeTemplate>(MessageKinds.SignInCodeEmail, t => t.Render);
        services.AddEmail<AccountNoticeEmail, AccountNoticeTemplate>(MessageKinds.AccountNoticeEmail, t => t.Render);
        services.AddEmail<EmailChangeCodeEmail, EmailChangeTemplates>(MessageKinds.EmailChangeCodeEmail, t => t.Code);
        services.AddEmail<EmailChangeTakenEmail, EmailChangeTemplates>(MessageKinds.EmailChangeTakenEmail, t => t.Taken);
        services.AddEmail<EmailChangedEmail, EmailChangeTemplates>(MessageKinds.EmailChangedEmail, t => t.Changed);
        services.AddEmail<EmailRestoredEmail, EmailChangeTemplates>(MessageKinds.EmailRestoredEmail, t => t.Restored);
        services.AddEmail<ModerationNoticeEmail, ModerationNoticeTemplate>(MessageKinds.ModerationNoticeEmail, t => t.Render);
        services.AddEmail<ReportDecidedEmail, ReportDecidedTemplate>(MessageKinds.ReportDecidedEmail, t => t.Render);
        services.AddEmail<WritingRestrictionEmail, WritingRestrictionTemplate>(MessageKinds.WritingRestrictionEmail, t => t.Render);
        services.AddEmail<FeedbackReplyEmail, FeedbackTemplates>(MessageKinds.FeedbackReplyEmail, t => t.Reply);
        services.AddEmail<FeedbackNoticeEmail, FeedbackTemplates>(MessageKinds.FeedbackNoticeEmail, t => t.Notice);
        services.AddEmail<PledgeCodeEmail, PledgeTemplates>(MessageKinds.PledgeCodeEmail, t => t.Code);
        services.AddEmail<PledgeConfirmedEmail, PledgeTemplates>(MessageKinds.PledgeConfirmedEmail, t => t.Confirmed);
        services.AddEmail<PledgeOutcomeEmail, PledgeTemplates>(MessageKinds.PledgeOutcomeEmail, t => t.Outcome);
        services.AddEmail<PledgeReminderEmail, PledgeTemplates>(MessageKinds.PledgeReminderEmail, t => t.Reminder);
        services.AddEmail<DigestReviewEmail, DigestReviewTemplate>(MessageKinds.DigestReviewEmail, t => t.Render);
        services.AddEmail<OrganisationCodeEmail, OrganisationTemplates>(MessageKinds.OrganisationCodeEmail, t => t.Render);
        services.AddEmail<OrganisationNoticeEmail, OrganisationTemplates>(MessageKinds.OrganisationNoticeEmail, t => t.Render);
        services.AddEmail<ProfileNoticeEmail, AccountNoticeTemplate>(MessageKinds.ProfileNoticeEmail, t => t.Profile);

        // Design 8.24: the parts of the gathered email, in the switches' order; each kind's email alone and its part of the gathered one.
        services.AddSingleton<GatheredTemplates>();
        services.AddEmail<GatheredNoticesEmail, GatheredTemplates>(MessageKinds.GatheredNoticesEmail, t => t.Render);
        services.AddNotice<FollowPlannedEmail, FollowTemplates>(MessageKinds.FollowPlannedEmail, 10, t => t.Planned, t => t.PlannedPart);
        services.AddNotice<FollowCommitteeEmail, FollowTemplates>(MessageKinds.FollowCommitteeEmail, 15, t => t.Committee, t => t.CommitteePart);
        services.AddNotice<FollowVotedEmail, FollowTemplates>(MessageKinds.FollowVotedEmail, 20, t => t.Voted, t => t.VotedPart);
        services.AddNotice<FollowClosedEmail, FollowTemplates>(MessageKinds.FollowClosedEmail, 25, t => t.Closed, t => t.ClosedPart);
        services.AddNotice<FollowProposalsEmail, FollowTemplates>(MessageKinds.FollowProposalsEmail, 28, t => t.NewProposals, t => t.NewProposalsPart);
        services.AddNotice<FollowTagBillEmail, FollowTemplates>(MessageKinds.FollowTagBillEmail, 29, t => t.TagBill, t => t.TagBillsPart);
        services.AddNotice<FollowStatementEmail, FollowTemplates>(MessageKinds.FollowStatementEmail, 30, t => t.Statement, t => t.StatementPart);
        services.AddNotice<FollowResponsesEmail, FollowTemplates>(MessageKinds.FollowResponsesEmail, 40, t => t.Responses, t => t.ResponsesPart);
        services.AddNotice<FollowMemberEmail, FollowTemplates>(MessageKinds.FollowMemberEmail, 50, t => t.Member, t => t.MemberPart);
        services.AddNotice<CommentNoticeEmail, FollowTemplates>(MessageKinds.CommentNoticeEmail, 60, t => t.Comments, t => t.CommentsPart);
        services.AddNotice<ProposalNewsEmail, FollowTemplates>(MessageKinds.ProposalNewsEmail, 70, t => t.Proposal, t => t.ProposalsPart);
        services.AddEmail<MpTakeoverLinkEmail, MpTemplates>(MessageKinds.MpTakeoverLinkEmail, t => t.Render);
        services.AddEmail<MpOfficeInvitationEmail, MpTemplates>(MessageKinds.MpOfficeInvitationEmail, t => t.OfficeInvitation);
        services.AddEmail<MpResponseNoticeEmail, MpTemplates>(MessageKinds.MpResponseNoticeEmail, t => t.Response);
        services.AddEmail<MpMail.MpDigestEmail, MpMailTemplates>(MpMail.MpMailKinds.Digest, t => t.Digest);
        services.AddEmail<MpMail.MpIntroductionEmail, MpMailTemplates>(MpMail.MpMailKinds.Introduction, t => t.Introduction);
        services.AddEmail<MpMail.MpMailNoticeEmail, MpMailTemplates>(MpMail.MpMailKinds.Notice, t => t.Notice);
        services.AddSingleton<AlertTemplates>();
        services.AddEmail<AlertEmail, AlertTemplates>(MessageKinds.AlertEmail, t => t.Alert);
        services.AddEmail<AlertTestEmail, AlertTemplates>(MessageKinds.AlertTestEmail, t => t.Test);
        services.AddSingleton<INotificationsDispatcher, OutboxDispatcher>();
        AddPushDispatcher(services, configuration);

        // Design 9.4: the alerts, checked by the worker. The Parliament and Identity modules add their own sources.
        services.AddSingleton<ISiteCertificate, SiteCertificate>();
        services.AddScoped<IAlertSource, EmailsStoppedSource>();
        services.AddScoped<IAlertSource, BouncesSource>();
        services.AddScoped<IAlertSource, AgendaFailingSource>();
        services.AddScoped<IAlertSource, BackupMissedSource>();
        services.AddScoped<IAlertSource, CertificateSource>();
        services.AddScoped<IAlertCheck, AlertCheck>();
        return services;
    }

    /// <summary>
    /// Sending phone notifications (design 8.34): the browsers' push services join the worker's allowlist only where the site has
    /// its push key. A browser's address there is a secret, so its client writes no log line and no trace, and sends no trace
    /// headers either.
    /// </summary>
    private static void AddPushDispatcher(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IPushDispatcher, Push.PushDispatcher>();
        services.AddHttpClient(Push.PushDispatcher.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(15))
            .ConfigurePrimaryHttpMessageHandler(() =>
            {
                var handler = OutboundAllowlist.PrimaryHandler(configuration.GetValue<bool>(OutboundAllowlist.IPv4OnlyKey) ? AddressFamily.InterNetwork : AddressFamily.Unspecified);
                handler.ActivityHeadersPropagator = null;
                return handler;
            })
            .RemoveAllLoggers();
        if (!string.IsNullOrWhiteSpace(configuration[Push.PushKeys.ConfigurationKey]))
        {
            foreach (var host in Push.PushRules.Hosts.Keys)
            {
                services.AddOutboundHost(host);
            }
        }
    }

    private static void AddEmail<TModel, TTemplate>(this IServiceCollection services, string kind, Func<TTemplate, Func<TModel, EmailMessage>> render)
        where TModel : class
        where TTemplate : notnull =>
        services.AddSingleton<IEmailRenderer>(sp => new EmailRenderer<TModel>(kind, render(sp.GetRequiredService<TTemplate>())));

    /// <summary>
    /// A kind of the rhythm (design 8.24): <paramref name="kind"/> is the outbox kind of the email the thing is alone, which
    /// <paramref name="alone"/> writes; <paramref name="part"/> writes its part of the gathered email (heading and lines) from the things
    /// of that kind, at the place <paramref name="order"/> (the switches' order: 10 planned, 20 voted, 25 closed without a vote (the voted
    /// switch), 28 new proposals, 29 bills registered with a followed tag, 30 statements, 40 answers, 50 followed members, 60 comments under one's own arguments, 70 supported proposals).
    /// </summary>
    private static void AddNotice<TModel, TTemplate>(
        this IServiceCollection services, string kind, int order, Func<TTemplate, Func<TModel, EmailMessage>> alone, Func<TTemplate, Func<IReadOnlyList<TModel>, string>> part)
        where TModel : class
        where TTemplate : notnull
    {
        services.AddEmail(kind, alone);
        services.AddSingleton<INoticePart>(sp =>
        {
            var template = sp.GetRequiredService<TTemplate>();
            return new NoticePart<TModel>(kind, order, alone(template), part(template));
        });
    }
}
