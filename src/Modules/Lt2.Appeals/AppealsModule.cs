using Lt2.Appeals.Application;
using Lt2.Appeals.Infrastructure;
using Lt2.Appeals.Screening;
using Lt2.SharedKernel;
using Lt2.SharedKernel.Http;
using Lt2.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Lt2.Appeals;

/// <summary>
/// Registration of the Appeals module (design 8, 8.12): bills' records, positions, arguments, endorsements, reports, moderation.
/// Needs <see cref="IParticipants"/> and <see cref="IOrganisationCodeSwitch"/> (Identity), <see cref="IBillCatalogue"/> (Parliament), <see cref="ISettings"/>,
/// <see cref="IAuditLog"/> (Audit) and <see cref="IOutbox"/> (Notifications) from the host.
/// </summary>
public static class AppealsModule
{
    public const string Schema = "appeals";

    public static IServiceCollection AddAppealsModule(this IServiceCollection services)
    {
        // A context per operation: a page renders several components at once, and they must not share one context.
        // Pooled (design 9.5): a page makes a context for each read, and making one costs more than many a read does.
        services.AddPooledDbContextFactory<AppealsDb>((sp, options) => options.UseLt2Npgsql(sp.GetRequiredService<NpgsqlDataSource>(), Schema));
        services.AddSingleton<IModuleDatabase, AppealsModuleDatabase>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IPositionErasure, PositionErasure>();

        // Design 6.2, 6.6: Identity tells who confirmed their identity; only the counts of confirmed persons use it.
        services.AddSingleton<IConfirmedPersons, ConfirmedPersons>();

        // Design 8.5.4: Identity ends the MP's own account's representative roles at the take-over.
        services.AddSingleton<IOrganisationRoles, OrganisationRoles>();

        // Design 6.2: representatives are told when an administrator sets the day their requirement holds from.
        services.AddScoped<ISettingEffect, RepresentativeNotices>();

        // Design 6.2: Identity asks whether a writing restriction holds before a display name changes.
        services.AddSingleton<IWritingRestrictions, WritingRestrictions>();
        services.AddSingleton<IPreScreening, RuleBasedPreScreening>();

        // Design 8.11.4: the "not configured" assistant unless AddAiAssistant registered the Claude one first.
        services.TryAddSingleton<IAiAssistant, Ai.NotConfiguredAiAssistant>();

        // Design 8.13: nothing reads the bills' official texts unless the host adds the Parliament module's e-seimas reader.
        services.TryAddSingleton<IBillTextSource, Ai.UnavailableBillTextSource>();
        services.AddKeyedSingleton<SummaryJobNotices>(nameof(DescriptionSummaries));
        services.AddScoped<IDescriptionSummaries, DescriptionSummaries>();

        // Design 8.13.3: nor the newest texts a description is checked against, outside the worker.
        services.TryAddSingleton<INewestBillTexts, Ai.UnavailableNewestBillTexts>();
        services.AddKeyedSingleton<SummaryJobNotices>(nameof(DescriptionCheckRun));
        services.AddScoped<IDescriptionCheckRun, DescriptionCheckRun>();

        // Design 8.13.4: which bills many are likely to care about, judged from their descriptions after the summary job.
        services.AddKeyedSingleton<SummaryJobNotices>(nameof(BroadInterestRun));
        services.AddScoped<IBroadInterestRun, BroadInterestRun>();
        services.AddKeyedSingleton<SummaryJobNotices>(nameof(TagRun));
        services.AddScoped<ITagRun, TagRun>();
        services.AddScoped<ITagModeration, BillTags>();
        services.AddScoped<AppealReads>();
        services.AddScoped(sp => new RecordsOfRequest(sp.GetRequiredService<IDbContextFactory<AppealsDb>>(), sp.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>()));

        // Design 8.12.5: the search copy of the bill catalogue and the one search of bills.
        services.AddScoped<IBillCards, BillCards>();
        services.AddScoped<BillRecords>();
        services.AddScoped<ReportNotices>();
        services.AddScoped<ModerationRecorder>();
        services.AddScoped<IAppealsModule, AppealsService>();
        services.AddScoped<BillAttentionReads>();
        services.AddScoped<UndescribedBillReads>();
        services.AddScoped<DescriptionCheckReads>();
        services.AddScoped<IDescriptionAsks, DescriptionAsks>();
        services.AddScoped<ModerationService>();
        services.AddScoped<IAppealsModeration>(sp => sp.GetRequiredService<ModerationService>());

        // Design 8.3: the account of whoever wrote an item, for the administrators' lock; the host passes the id to Identity.
        services.AddScoped<IAuthorLookup, AuthorLookup>();

        // Design 8.14.14 (stage A): organisations and their statements, in this module beside the moderation they use.
        services.AddScoped<OrganisationReads>();
        services.AddScoped<IOrganisations, OrganisationsService>();
        services.AddScoped<IOrganisationModeration, OrganisationModerationService>();

        // Design 8.5.5: MPs' responses, keyed by the Seimas person number; who may speak for an MP is the host's question to
        // Identity. Needs IMpLinks (Identity) and IMpDirectory (Parliament) for the moderators' notices.
        services.AddScoped<MpResponsesService>();
        services.AddScoped<IMpResponses>(sp => sp.GetRequiredService<MpResponsesService>());
        services.AddScoped<IMpResponseModeration>(sp => sp.GetRequiredService<MpResponsesService>());

        // Design 8.20.1: the responses the followers' daily email tells about (Notifications reads them through this).
        services.AddScoped<IMpResponseFeed, MpResponseFeed>();
        services.AddScoped<IRecordClosureFeed, RecordClosureFeed>();
        services.AddScoped<IReadableTitles, ReadableTitles>();

        // Design 7.2: the Parliament module refuses correcting a record's closing vote out of the adoption stage.
        services.AddScoped<IClosingVotes, ClosingVotes>();

        // Design 8.25: a member's published arguments, for their public page and the follow emails about them.
        services.AddScoped<IMemberTexts, MemberTexts>();

        // Design 8.35: "Veikla", what a member did here, and the texts its news is about.
        services.AddScoped<IMemberActivity, MemberActivity>();
        services.AddScoped<IMpTextFeed, MpTextFeed>();

        // Design 8.11.8: what is new to a member on the bills they follow, since the moments Notifications keeps on the follows.
        services.AddScoped<IBillNews, BillNewsReads>();

        // Design 8.23: comments under arguments, statements and responses, their moderation, and the author's notice feed.
        services.AddScoped<CommentsService>();
        services.AddScoped<IComments>(sp => sp.GetRequiredService<CommentsService>());
        services.AddScoped<ICommentModeration>(sp => sp.GetRequiredService<CommentsService>());
        services.AddScoped<ICommentFeed>(sp => sp.GetRequiredService<CommentsService>());

        // Design 8.33.2: supporting a proposal to a bill.
        services.AddScoped<IProposalSupports, ProposalSupportService>();
        services.AddScoped<IProposalSupporters, ProposalSupporters>();

        // Design 8.33.7: the arguments and comments that name a proposal.
        services.AddScoped<IProposalMentions, ProposalMentionReads>();

        // Design 8.36: the arguments and comments that mention an MP.
        services.AddScoped<IMpTags, MpTagReads>();
        services.AddScoped<IMemberTags, MpTagReads>();
        services.AddScoped<IHandledRejections, HandledRejections>();

        // Design 8.33.3: proposals to the bills many are likely to care about are described first (Parliament).
        services.AddScoped<IBroadInterestMarks, BroadInterestMarks>();
        services.AddScoped<IOpenBills, OpenBills>();
        services.AddMemoryCache();
        services.AddScoped<TaggedBills>();
        services.AddScoped<ISimilarBills, SimilarBills>();
        services.AddScoped<ITagDirectory, TagDirectory>();

        // Design 8.14.14 (stage B): following organisations reads them through this; the codes are Identity's (IOrganisationCodeSwitch).
        services.AddScoped<IOrganisationDirectory, OrganisationDirectory>();
        services.AddScoped<IAppealsMaintenance, AppealsMaintenance>();
        services.AddScoped<IDigestSource, DigestSource>();
        services.AddScoped<IAccountData, AccountData>();
        return services;
    }

    /// <summary>
    /// The Claude assistant for the description draft (design 8.11.4), registered only when <c>Ai:Provider</c> is
    /// <c>claude</c> and <c>Ai:ApiKey</c> is set; otherwise the "not configured" one stays and no draft is offered. Call before
    /// <see cref="AddAppealsModule"/>. The caller adds the provider's host to the outbound allowlist.
    /// </summary>
    public static IServiceCollection AddAiAssistant(this IServiceCollection services, Microsoft.Extensions.Configuration.IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var key = configuration[Ai.AiConfiguration.ApiKey]?.Trim();
        if (!Ai.AiConfiguration.IsClaude(configuration[Ai.AiConfiguration.Provider], key))
        {
            return services;
        }

        // Design 6.4: the provider's host, and only it, joins the outbound allowlist of the host that switched it on.
        services.AddOutboundHost(Ai.AiConfiguration.ClaudeHost);
        services.AddHttpClient(Ai.AiConfiguration.HttpClientName, c => c.Timeout = TimeSpan.FromMinutes(5));
        services.AddSingleton<IAiAssistant>(sp => new Ai.ClaudeAiAssistant(
            sp.GetRequiredService<IHttpClientFactory>(),
            key!,
            new ScopedSettings(sp.GetRequiredService<IServiceScopeFactory>()),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<Ai.ClaudeAiAssistant>>()));
        return services;
    }

    /// <summary>The AI provider's host when the provider is configured (design 8.11.4), for the outbound allowlist; otherwise null.</summary>
    public static string? AiProviderHost(Microsoft.Extensions.Configuration.IConfiguration configuration) =>
        Ai.AiConfiguration.IsClaude(configuration?[Ai.AiConfiguration.Provider], configuration?[Ai.AiConfiguration.ApiKey]) ? Ai.AiConfiguration.ClaudeHost : null;

    /// <summary>Reads a setting in a scope of its own: the settings reader is scoped, the assistant a singleton.</summary>
    private sealed class ScopedSettings(IServiceScopeFactory scopes) : ISettings
    {
        public async Task<T> GetAsync<T>(SettingKey<T> key, CancellationToken cancellationToken = default)
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ISettings>().GetAsync(key, cancellationToken);
        }

        public async Task<T> GetCommittedAsync<T>(SettingKey<T> key, CancellationToken cancellationToken = default)
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ISettings>().GetCommittedAsync(key, cancellationToken);
        }
    }
}
