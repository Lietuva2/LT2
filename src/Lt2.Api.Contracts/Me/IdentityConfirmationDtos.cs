using FluentValidation;
using Microsoft.Extensions.Localization;

namespace Lt2.Api.Contracts.Me;

/// <summary>Where confirming one's identity (design 6.2) happens.</summary>
public static class IdentityRoutes
{
    /// <summary>The caller's own confirmation: <c>GET</c> says whether there is one, <c>DELETE</c> removes it.</summary>
    public const string Mine = ApiRoutes.Me.Root + "/identity";

    public const string Start = Mine + "/start";

    public const string Complete = Mine + "/complete";

    /// <summary>The page the provider returns the person to, with its one-time <c>code</c> and <c>state</c> in the address.</summary>
    public const string ReturnPage = "/paskyra/tapatybe";

    /// <summary>The invented provider's page (a trial site only).</summary>
    public const string InventedPage = ReturnPage + "/bandymas";

    /// <summary>The account page's part.</summary>
    public const string AccountPart = "/paskyra/saugumas#identity";
}

/// <summary>
/// The caller's own confirmation (design 6.2). <paramref name="Offered"/>: confirming is possible on this site now;
/// <paramref name="ConfirmedAt"/>: when they did, null when they have not; <paramref name="Invented"/>: a trial site's invented provider;
/// <paramref name="ByAdministrator"/>: an administrator confirmed it from their document.
/// </summary>
public sealed record IdentityConfirmationResponse(bool Offered, DateTimeOffset? ConfirmedAt, bool Invented, bool ByAdministrator = false);

/// <summary>The provider's page the browser goes to.</summary>
public sealed record IdentityStartResponse(string Url);

/// <summary>What the provider returned the person with, sent on in a request body.</summary>
public sealed record IdentityCompleteRequest
{
    public string State { get; init; } = "";

    public string Code { get; init; } = "";

    /// <summary>Neither value belongs in a log line.</summary>
    public override string ToString() => nameof(IdentityCompleteRequest);
}

/// <summary>Present and not too long: whether they are worth anything is the server's one answer.</summary>
public sealed class IdentityCompleteRequestValidator : AbstractValidator<IdentityCompleteRequest>
{
    public IdentityCompleteRequestValidator(IStringLocalizer<ValidationMessages> l)
    {
        RuleFor(x => x.State).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage(l["Identity.Answer"])
            .MaximumLength(200).WithMessage(l["Identity.Answer"]);
        RuleFor(x => x.Code).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage(l["Identity.Answer"])
            .MaximumLength(2000).WithMessage(l["Identity.Answer"]);
    }
}

/// <summary>Confirming one's identity (design 6.2): optional, gates nothing.</summary>
public interface IIdentityConfirmationApi
{
    Task<ApiResult<IdentityConfirmationResponse>> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>The provider's page to go to; refused with <c>identity.unavailable</c>, <c>identity.confirmed-already</c> or <c>identity.limit</c>.</summary>
    Task<ApiResult<IdentityStartResponse>> StartAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The provider's answer, in the session that started: <c>identity.attempt-invalid</c>, <c>identity.not-confirmed</c>,
    /// <c>identity.underage</c> or <c>identity.other-account</c> when it confirms nobody here.
    /// </summary>
    Task<ApiResult> CompleteAsync(IdentityCompleteRequest request, CancellationToken cancellationToken = default);

    Task<ApiResult> RemoveAsync(CancellationToken cancellationToken = default);
}
