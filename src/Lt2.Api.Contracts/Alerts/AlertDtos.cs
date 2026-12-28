using FluentValidation;
using Lt2.Vocabulary;
using Microsoft.Extensions.Localization;

namespace Lt2.Api.Contracts.Alerts;

/// <summary>The site's alerts (design 9.4): what each says now, and which of them a moderator or an administrator gets.</summary>
public static class AlertRoutes
{
    /// <summary><c>GET</c> the alerts and one's own choice; <c>PUT</c> changes the choice.</summary>
    public const string Alerts = ApiRoutes.Prefix + "/moderation/alerts";

    /// <summary><c>POST</c> sends a test email to one's own address.</summary>
    public const string Test = Alerts + "/test";

    public const string Page = "/moderavimas/ispejimai";
}

/// <summary>One alert.</summary>
/// <param name="Kind">One of <see cref="AlertKinds"/>.</param>
/// <param name="State">One of <see cref="AlertStates"/>.</param>
/// <param name="Since">Since when it says so; null before the first check.</param>
/// <param name="CheckedAt">When it was last checked; null before the first check.</param>
/// <param name="Detail">What was seen, one sentence, while it is raised.</param>
/// <param name="Received">Whether anyone gets it; never who.</param>
public sealed record AlertResponse(string Kind, string State, DateTimeOffset? Since, DateTimeOffset? CheckedAt, string? Detail, bool Received);

/// <param name="Alerts">Every alert, in the order of <see cref="AlertKinds.All"/>.</param>
/// <param name="Mine">The kinds the person asking gets.</param>
public sealed record AlertsResponse(IReadOnlyList<AlertResponse> Alerts, IReadOnlyList<string> Mine);

public sealed record ChooseAlertsRequest
{
    /// <summary>Every alert the person gets; none is allowed.</summary>
    public IReadOnlyList<string> Kinds { get; init; } = [];
}

public sealed class ChooseAlertsRequestValidator : AbstractValidator<ChooseAlertsRequest>
{
    public ChooseAlertsRequestValidator(IStringLocalizer<ValidationMessages> l) =>
        RuleFor(x => x.Kinds).Must(kinds => kinds is not null && kinds.All(k => AlertKinds.All.Contains(k))).WithMessage(l["Alerts.Kinds"]);
}

/// <summary>The staff's screen "Įspėjimai" (design 9.4).</summary>
public interface IAlertsApi
{
    Task<ApiResult<AlertsResponse>> GetAsync(CancellationToken cancellationToken = default);

    Task<ApiResult> ChooseAsync(ChooseAlertsRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IAlertsApi>();

    Task<ApiResult> TestAsync(CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IAlertsApi>();
}
