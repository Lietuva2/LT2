using FluentValidation;
using Lt2.Vocabulary;
using Microsoft.Extensions.Localization;

namespace Lt2.Api.Contracts.Me;

/// <summary>Where confirming one's identity (design 6.2) happens.</summary>
public static class IdentityRoutes
{
    /// <summary>The caller's own confirmation: <c>GET</c> says whether there is one, <c>DELETE</c> removes it.</summary>
    public const string Mine = ApiRoutes.Me.Root + "/identity";

    public const string Start = Mine + "/start";

    public const string Complete = Mine + "/complete";

    /// <summary>The one-time code an administrator gave for replacing a lost passkey.</summary>
    public const string PasskeyCode = Mine + "/passkey-code";

    /// <summary>The page the provider returns the person to, with its one-time <c>code</c> and <c>state</c> in the address.</summary>
    public const string ReturnPage = "/paskyra/tapatybe";

    /// <summary>The invented provider's page (a trial site only).</summary>
    public const string InventedPage = ReturnPage + "/bandymas";

    /// <summary>The account page's part.</summary>
    public const string AccountPart = "/paskyra/saugumas#identity";

    /// <summary>The line on a bill's page that says the identity is confirmed now; what the address has after its <c>#</c> when the person comes back to it.</summary>
    public const string ConfirmedPart = "side-confirmed";

    /// <summary>
    /// <see cref="AccountPart"/>, with the page the person comes from after the <c>#</c>, as a sign-in link has it (<see cref="LandingPath"/>): once
    /// confirmed they go back to it. It stays in that visit's address. A path <see cref="LandingPath.Accept"/> does not take is left out.
    /// </summary>
    public static string ConfirmLink(string? from) =>
        LandingPath.Accept(from) is { } path ? $"{AccountPart}&{LandingPath.Parameter}={Uri.EscapeDataString(path)}" : AccountPart;

    /// <summary>Where a person who confirmed goes: the page they came from, on a bill's page to the line that says it is done; the account page's part when they started there.</summary>
    public static string AfterConfirming(string? from) => LandingPath.Accept(from) switch
    {
        null => AccountPart,
        { } bill when bill.StartsWith("/seimas/", StringComparison.Ordinal) && bill.LastIndexOf('/') == "/seimas".Length => bill + "#" + ConfirmedPart,
        { } path => path,
    };

    /// <summary>The account page's passkeys, where a lost one is replaced.</summary>
    public const string PasskeysPart = "/paskyra/saugumas#passkeys";
}

/// <summary>
/// The caller's own confirmation (design 6.2). <paramref name="Offered"/>: confirming at a provider is possible on this site now;
/// <paramref name="ConfirmedAt"/>: when they did, null when they have not; <paramref name="Invented"/>: a trial site's invented provider;
/// <paramref name="ByAdministrator"/>: an administrator confirmed it from their document.
/// </summary>
public sealed record IdentityConfirmationResponse(bool Offered, DateTimeOffset? ConfirmedAt, bool Invented, bool ByAdministrator = false)
{
    /// <summary>Confirming is on without a provider: an administrator who sees the person's document is the one way. <see cref="Offered"/> is then false.</summary>
    public bool OnlyByAdministrator { get; init; }

    /// <summary>Confirmed persons are counted at night on this site now (design 6.6), whichever way they confirm; false while confirming is switched off.</summary>
    public bool Counting { get; init; }

    /// <summary>The day from which speaking for an organisation needs a confirmed identity and a passkey; null when it does not.</summary>
    public DateOnly? RepresentativesFrom { get; init; }

    /// <summary>What this session lacks for speaking for an organisation now: <c>representative.identity-required</c>, <c>representative.passkey-required</c> or null.</summary>
    public string? RepresentativeRefusal { get; init; }

    /// <summary>Who confirms at the provider may ask that their name be taken from it and shown as confirmed (<see cref="IdentityStartRequest.ShowName"/>).</summary>
    public bool NameOffered { get; init; }

    /// <summary>The caller's display name is their confirmed one, marked beside their arguments and comments now.</summary>
    public bool NameShown { get; init; }

    /// <summary>The display name came from the provider and was not changed since, also while the site marks no such name: removing the confirmation leaves it.</summary>
    public bool NameTaken { get; init; }
}

/// <summary>What proving one's identity is for: <c>confirm</c> (the account's person), or <c>passkey</c> (they are here again and replace a lost passkey).</summary>
public sealed record IdentityStartRequest
{
    public string Purpose { get; init; } = IdentityPurposes.Confirm;

    /// <summary>
    /// "Rodyti mano patvirtintą vardą": the provider is asked for the name too, and it becomes the display name. Without it the
    /// provider is not asked and the site does not receive the name. For <c>confirm</c> only.
    /// </summary>
    public bool ShowName { get; init; }
}

public sealed class IdentityStartRequestValidator : AbstractValidator<IdentityStartRequest>
{
    public IdentityStartRequestValidator(IStringLocalizer<ValidationMessages> l) =>
        RuleFor(x => x.Purpose).Must(p => p is IdentityPurposes.Confirm or IdentityPurposes.Passkey).WithMessage(l["Identity.Answer"]);
}

/// <summary>What was proved: the <see cref="IdentityStartRequest.Purpose"/> it was started for. <paramref name="NameConfirmed"/>: whether the
/// confirmed name became the display name, null when it was not asked for.</summary>
public sealed record IdentityCompleteResponse(string Purpose, bool? NameConfirmed = null);

/// <summary>An administrator's one-time code for replacing a lost passkey.</summary>
public sealed record IdentityPasskeyCodeRequest
{
    public string Code { get; init; } = "";

    /// <summary>The code belongs in no log line.</summary>
    public override string ToString() => nameof(IdentityPasskeyCodeRequest);
}

public sealed class IdentityPasskeyCodeRequestValidator : AbstractValidator<IdentityPasskeyCodeRequest>
{
    public IdentityPasskeyCodeRequestValidator(IStringLocalizer<ValidationMessages> l) =>
        RuleFor(x => x.Code).Cascade(CascadeMode.Stop).NotEmpty().WithMessage(l["Identity.PasskeyCode"]).MaximumLength(100).WithMessage(l["Identity.PasskeyCode"]);
}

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

/// <summary>Confirming one's identity (design 6.2), which only speaking for an organisation may need.</summary>
public interface IIdentityConfirmationApi
{
    Task<ApiResult<IdentityConfirmationResponse>> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The provider's page to go to; refused with <c>identity.unavailable</c>, <c>identity.confirmed-already</c>, <c>identity.limit</c>, and
    /// for a passkey with <c>identity.nothing-to-prove</c> or <c>identity.confirm-first</c>. Asking for the name:
    /// <c>identity.name-unavailable</c>, and <c>writing.restricted</c> to a restricted member.
    /// </summary>
    Task<ApiResult<IdentityStartResponse>> StartAsync(IdentityStartRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IIdentityConfirmationApi>();

    /// <summary>
    /// The provider's answer, in the session that started: <c>identity.attempt-invalid</c>, <c>identity.not-confirmed</c>,
    /// <c>identity.underage</c> or <c>identity.other-account</c> when it confirms nobody here;
    /// <c>identity.other-person</c> when a passkey was to be replaced and somebody else came back.
    /// </summary>
    Task<ApiResult<IdentityCompleteResponse>> CompleteAsync(IdentityCompleteRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IIdentityConfirmationApi>();

    /// <summary>The administrator's code: this session may replace the passkey for ten minutes; <c>identity.passkey-code-invalid</c> otherwise.</summary>
    Task<ApiResult> UsePasskeyCodeAsync(IdentityPasskeyCodeRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IIdentityConfirmationApi>();

    Task<ApiResult> RemoveAsync(CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IIdentityConfirmationApi>();
}
