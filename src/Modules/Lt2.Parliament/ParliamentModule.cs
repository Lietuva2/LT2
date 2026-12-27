using Lt2.Parliament.Import;
using Lt2.Parliament.Import.Client;
using Lt2.Parliament.Infrastructure;
using Lt2.Parliament.Statistics;
using Lt2.SharedKernel;
using Lt2.SharedKernel.Http;
using Lt2.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Lt2.Parliament;

/// <summary>Registration of the Parliament module: its schema and DbContext, and in the worker the open-data import.</summary>
public static class ParliamentModule
{
    public const string Schema = "parliament";

    public static IServiceCollection AddParliamentModule(this IServiceCollection services)
    {
        // A factory as well as the scoped context: the read side takes a context per call, because the layout and the
        // page query at the same time while a page is rendered on the server (one shared context failed with a 500).
        // Pooled (design 9.5): a page makes a context for each read, and making one costs more than many a read does.
        services.AddPooledDbContextFactory<ParliamentDb>((sp, options) => options.UseLt2Npgsql(sp.GetRequiredService<NpgsqlDataSource>(), Schema));
        services.AddSingleton<IModuleDatabase, ParliamentModuleDatabase>();
        services.AddMemoryCache();
        services.AddScoped<IParliamentDataNotice, ParliamentDataNotice>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IParliamentQueries, ParliamentQueries>();
        services.AddScoped<IBillCatalogue, BillCatalogue>();
        services.AddScoped<IPlannedAgenda, PlannedAgenda>();
        services.AddScoped<ICommitteeAgenda, CommitteeAgenda>();
        services.AddScoped<IBillCheckpoints, BillCheckpointReads>();
        services.AddScoped<IMpDirectory, MpDirectory>();

        // Design 7.2: a moderator's correction of a vote's classification (needs IClosingVotes from Appeals and IAuditLog).
        services.AddScoped<IVoteClassifications, Application.VoteCorrections>();
        services.AddScoped<IDebateSummaries, Application.DebateWrites>();

        // Design 8.33: proposals as the Appeals module and the host need them (needs IHandledRejections from Appeals), and a moderator's description of one.
        services.AddScoped<Infrastructure.BillProposalReads>();
        services.AddScoped<IBillProposals>(sp => sp.GetRequiredService<Infrastructure.BillProposalReads>());
        services.AddScoped<IProposalDescriptions, Application.ProposalDescriptionWrites>();

        // Design 8.4: staff enter a sitting day's agenda (needs IAuditLog).
        services.AddScoped<IAgendaEntries, Application.AgendaEntries>();
        services.AddScoped<Application.CommitteeWork>();
        services.AddScoped<ICommitteeWork>(s => s.GetRequiredService<Application.CommitteeWork>());
        services.AddScoped<ICommitteeReads>(s => s.GetRequiredService<Application.CommitteeWork>());

        // Design 8.19.3: the one way an official address leaves this module, for sending MP mail only.
        services.AddScoped<IMpMailAddresses, MpDirectory>();
        return services;
    }

    /// <summary>
    /// The Seimas open-data client (worker only; the web host never calls the Seimas). Retries, time-outs and a circuit
    /// breaker come from <c>Microsoft.Extensions.Http.Resilience</c>; the host must be on <c>Outbound:AllowedHosts</c>.
    /// </summary>
    public static IServiceCollection AddParliamentImport(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection(SeimasOptions.Section);
        var seimas = section.Get<SeimasOptions>() ?? new SeimasOptions();

        services.AddOutboundAllowlist(configuration);
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<SeimasOptions>()
            .Bind(section)
            .Validate(o => o.BaseAddress is { IsAbsoluteUri: true } address && address.AbsolutePath.EndsWith('/'),
                "Seimas:BaseAddress must be an absolute address ending in a slash.")
            .ValidateOnStart();
        services.AddSingleton<SeimasThrottle>();
        services.AddHttpClient(SeimasClient.HttpClientName, (sp, http) =>
            {
                http.BaseAddress = sp.GetRequiredService<IOptions<SeimasOptions>>().Value.BaseAddress;
                http.Timeout = Timeout.InfiniteTimeSpan; // the resilience pipeline owns the time-outs
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Lietuva2.0-import/1.0");
            })
            .AddStandardResilienceHandler(o =>
            {
                var attempt = TimeSpan.FromSeconds(seimas.AttemptTimeoutSeconds);
                o.AttemptTimeout.Timeout = attempt;
                o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(Math.Max(seimas.TotalTimeoutSeconds, seimas.AttemptTimeoutSeconds));
                o.Retry.MaxRetryAttempts = Math.Max(1, seimas.RetryAttempts);
                o.Retry.Delay = TimeSpan.FromSeconds(seimas.RetryDelaySeconds);
                o.Retry.BackoffType = Polly.DelayBackoffType.Exponential;
                o.Retry.UseJitter = true;
                o.CircuitBreaker.SamplingDuration = attempt * 2 + TimeSpan.FromSeconds(1);
            });
        services.AddTransient<ISeimasClient, SeimasClient>();
        services.AddScoped<IParliamentStatistics, ParliamentStatistics>();
        services.AddScoped<IParliamentImport, ParliamentImporter>();
        services.AddScoped<IAlertSource, ImportLateSource>();
        services.AddParliamentAgenda(configuration);
        services.AddParliamentAgendaDocuments(configuration);
        services.AddParliamentBillTexts(configuration);
        services.AddParliamentProposals(configuration);
        services.AddParliamentLegalActs(configuration);

        // Design 8.13.3, "The check job": from e-seimas and the register, both added above; in place of the Appeals module's
        // "unavailable" source, whichever is registered first.
        services.RemoveAll<INewestBillTexts>();
        services.AddSingleton<INewestBillTexts, Import.BillTexts.NewestBillTextReader>();
        return services;
    }

    /// <summary>
    /// The Seimas's acts from the Register of Legal Acts through the data portal (design 7.2): behind
    /// <c>LegalActs:BaseAddress</c> (empty: not read), whose host joins the outbound allowlist when set, with retries and
    /// time-outs. Worker only.
    /// </summary>
    public static IServiceCollection AddParliamentLegalActs(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection(LegalActsOptions.Section);
        var acts = section.Get<LegalActsOptions>() ?? new LegalActsOptions();
        services.AddOutboundAllowlist(configuration);
        if (acts.BaseAddress is { IsAbsoluteUri: true } address)
        {
            services.AddOutboundHost(address.Host); // the source is switched on by its address alone
        }

        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<LegalActsOptions>()
            .Bind(section)
            .Validate(o => o.BaseAddress is null || (o.BaseAddress.IsAbsoluteUri && o.BaseAddress.AbsolutePath.EndsWith('/')),
                "LegalActs:BaseAddress must be empty or an absolute address ending in a slash.")
            .Validate(o => o.Limit is > 0 and <= 100_000, "LegalActs:Limit must be from 1 to 100000.")
            .ValidateOnStart();
        services.AddHttpClient(LegalActsClient.HttpClientName, http =>
            {
                http.Timeout = Timeout.InfiniteTimeSpan; // the resilience pipeline owns the time-outs
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Lietuva2.0-import/1.0");
            })
            .AddStandardResilienceHandler(o =>
            {
                o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(acts.TimeoutSeconds);
                o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(acts.TimeoutSeconds * 3);
                o.Retry.MaxRetryAttempts = 2;
                o.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(acts.TimeoutSeconds * 2 + 1);
            });
        services.AddTransient<ILegalActsClient, LegalActsClient>();
        return services;
    }

    /// <summary>
    /// The proposals to bills from data.gov.lt (design 7.2): behind <c>Proposals:BaseAddress</c> (empty: not read), whose
    /// host joins the outbound allowlist when set, with retries and time-outs. Worker only.
    /// </summary>
    public static IServiceCollection AddParliamentProposals(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection(ProposalsOptions.Section);
        var proposals = section.Get<ProposalsOptions>() ?? new ProposalsOptions();
        services.AddOutboundAllowlist(configuration);
        if (proposals.BaseAddress is { IsAbsoluteUri: true } address)
        {
            services.AddOutboundHost(address.Host); // the source is switched on by its address alone
        }

        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<ProposalsOptions>()
            .Bind(section)
            .Validate(o => o.BaseAddress is null || (o.BaseAddress.IsAbsoluteUri && o.BaseAddress.AbsolutePath.EndsWith('/')),
                "Proposals:BaseAddress must be empty or an absolute address ending in a slash.")
            .Validate(o => o.Limit > 0, "Proposals:Limit must be positive.")
            .ValidateOnStart();
        services.AddHttpClient(ProposalsClient.HttpClientName, http =>
            {
                http.Timeout = Timeout.InfiniteTimeSpan; // the resilience pipeline owns the time-outs
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Lietuva2.0-import/1.0");
            })
            .AddStandardResilienceHandler(o =>
            {
                o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(proposals.TimeoutSeconds);
                o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(proposals.TimeoutSeconds * 3);
                o.Retry.MaxRetryAttempts = 2;
                o.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(proposals.TimeoutSeconds * 2 + 1);
            });
        services.AddTransient<IProposalsClient, ProposalsClient>();
        return services;
    }

    /// <summary>
    /// The draft agenda documents, the main committees' conclusions, the bills' statuses, the debates' stenograms and
    /// the proposals' documents on e-seimas (design 8.4, "Reading the draft agenda"; 8.32.3; 7.2, "How a bill ended"; 8.29.4; 8.33.3): behind <c>ESeimas:BaseAddress</c> (empty: not read). Worker only.
    /// </summary>
    public static IServiceCollection AddParliamentAgendaDocuments(this IServiceCollection services, IConfiguration configuration)
    {
        AddESeimasClient(services, configuration);
        services.AddScoped<IAgendaDocuments, Import.Agenda.AgendaDocumentReader>();
        services.AddScoped<ICommitteeConclusions, Import.Conclusions.ConclusionReader>();
        services.AddScoped<IBillStatuses, Import.Outcomes.BillStatusReader>();
        services.AddScoped<IDebateSummaryRun, Import.Debates.DebateSummaryReader>();
        services.TryAddScoped<Import.Proposals.ProposalDescriber>();
        services.AddScoped<IProposalDescriptionRun, Import.Proposals.ProposalDescriptionReader>();
        return services;
    }

    /// <summary>
    /// A bill's official texts for its AI description (design 8.13, "Reading the official texts"): its text and explanatory
    /// note from e-seimas, behind <c>ESeimas:BaseAddress</c> (empty: <see cref="IBillTextSource.CanRead"/> is false). Both
    /// hosts: the web for a moderator's AI draft, the worker for the summary job. It takes the place of the Appeals module's
    /// "unavailable" source, whichever is registered first.
    /// </summary>
    public static IServiceCollection AddParliamentBillTexts(this IServiceCollection services, IConfiguration configuration)
    {
        AddESeimasClient(services, configuration);
        services.RemoveAll<IBillTextSource>();
        services.AddSingleton<IBillTextSource, Import.BillTexts.BillTextReader>();
        return services;
    }

    /// <summary>A moderator's ask for a proposal's description and for the bill's conclusions (design 8.33.3), from e-seimas behind <c>ESeimas:BaseAddress</c>. Web only.</summary>
    public static IServiceCollection AddParliamentProposalTexts(this IServiceCollection services, IConfiguration configuration)
    {
        AddESeimasClient(services, configuration);
        services.TryAddScoped<Import.Proposals.ProposalDescriber>();
        services.AddScoped<IProposalAiDescriptions, Application.ProposalAiDescriptions>();
        services.TryAddScoped<Import.Conclusions.ConclusionReader>();
        services.AddScoped<IBillConclusions, Application.BillConclusions>();
        return services;
    }

    /// <summary>Marks a collection that already holds the e-seimas client, so both callers can add it.</summary>
    private sealed class ESeimasClientAdded;

    /// <summary>
    /// The e-seimas client (<c>ESeimas:BaseAddress</c>; empty: not read), whose host joins the outbound allowlist when set,
    /// with retries and time-outs, and no cookies kept between requests. Added once.
    /// </summary>
    private static void AddESeimasClient(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (services.Any(d => d.ServiceType == typeof(ESeimasClientAdded)))
        {
            return;
        }

        services.AddSingleton<ESeimasClientAdded>();
        var section = configuration.GetSection(Import.Agenda.ESeimasOptions.Section);
        var documents = section.Get<Import.Agenda.ESeimasOptions>() ?? new Import.Agenda.ESeimasOptions();
        services.AddOutboundAllowlist(configuration);
        if (documents.BaseAddress is { IsAbsoluteUri: true } address)
        {
            services.AddOutboundHost(address.Host); // the source is switched on by its address alone
        }

        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<Import.Agenda.ESeimasOptions>()
            .Bind(section)
            .Validate(o => o.BaseAddress is null || (o.BaseAddress.IsAbsoluteUri && o.BaseAddress.AbsolutePath.EndsWith('/')),
                "ESeimas:BaseAddress must be empty or an absolute address ending in a slash.")
            .ValidateOnStart();
        services.AddHttpClient(Import.Agenda.AgendaDocumentReader.HttpClientName, http =>
            {
                http.Timeout = Timeout.InfiniteTimeSpan; // the resilience pipeline owns the time-outs
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Lietuva2.0-import/1.0");
            })
            .ConfigurePrimaryHttpMessageHandler((handler, _) =>
            {
                if (handler is SocketsHttpHandler sockets)
                {
                    sockets.UseCookies = false; // a read sends its own session's cookies; none are shared between reads
                }
            })
            .AddStandardResilienceHandler(o =>
            {
                o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(documents.TimeoutSeconds);
                o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(documents.TimeoutSeconds * 3);
                o.Retry.MaxRetryAttempts = 2;
                o.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(documents.TimeoutSeconds * 2 + 1);
            });
    }

    /// <summary>
    /// The agenda watcher (design 8.4): lrs.lt pages behind <c>Agenda:BaseAddress</c> (empty: off) and the outbound
    /// allowlist, with retries and time-outs. Worker only.
    /// </summary>
    public static IServiceCollection AddParliamentAgenda(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection(Import.Agenda.AgendaOptions.Section);
        var agenda = section.Get<Import.Agenda.AgendaOptions>() ?? new Import.Agenda.AgendaOptions();
        services.AddOutboundAllowlist(configuration);
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<Import.Agenda.AgendaOptions>()
            .Bind(section)
            .Validate(o => o.BaseAddress is null || (o.BaseAddress.IsAbsoluteUri && o.BaseAddress.AbsolutePath.EndsWith('/')),
                "Agenda:BaseAddress must be empty or an absolute address ending in a slash.")
            .ValidateOnStart();
        services.AddHttpClient(Import.Agenda.AgendaWatcher.HttpClientName, http =>
            {
                http.Timeout = Timeout.InfiniteTimeSpan;
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Lietuva2.0-agenda/1.0");
            })
            .AddStandardResilienceHandler(o =>
            {
                o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(agenda.TimeoutSeconds);
                o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(agenda.TimeoutSeconds * 4);
                o.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(agenda.TimeoutSeconds * 2 + 1);
            });
        services.AddScoped<IAgendaWatch, Import.Agenda.AgendaWatcher>();
        return services;
    }
}
