using Lt2.SharedKernel;

namespace Lt2.Identity.Application.Confirmation;

/// <summary>What the person is sent to the provider with; <paramref name="CodeChallenge"/> is the public half of the code exchange (PKCE, S256). The name is asked for only <paramref name="WithName"/>.</summary>
internal sealed record PersonRequest(string ReturnAddress, string State, string Nonce, string CodeChallenge, bool WithName = false);

/// <summary>What the person came back with, and what the attempt kept to check it by.</summary>
internal sealed record PersonAnswer(string ReturnAddress, string Code, string Nonce, string CodeVerifier, bool WithName = false)
{
    public override string ToString() => nameof(PersonAnswer);
}

/// <summary>
/// The person the provider confirmed: the personal code, the country that issued it, and whether they are 18.
/// Lives only until it is hashed; its text form says nothing, so no log line can hold it.
/// </summary>
internal sealed record ProvenPerson(string Country, string PersonalCode, bool Adult)
{
    /// <summary>The person's name as a display name (<see cref="Domain.ProfileRules.ConfirmedName"/>); null when it was not asked for or cannot be shown.</summary>
    public string? Name { get; init; }

    public override string ToString() => nameof(ProvenPerson);
}

/// <summary>
/// Who confirms an identity (design 6.2): Smart-ID and Mobile-ID through Authentigate, the invented one of a trial site, or none.
/// Another means (the EU wallet) is another implementation; nothing outside this folder knows which one it is.
/// </summary>
internal interface IPersonProvider
{
    bool IsConfigured { get; }

    /// <summary>The invented provider of a trial site: nobody's identity is confirmed there, and the page says so.</summary>
    bool IsInvented { get; }

    /// <summary>The provider's page for one attempt.</summary>
    Task<Result<Uri>> AddressAsync(PersonRequest request, CancellationToken cancellationToken);

    /// <summary>The person behind the answer, checked with the provider; <c>identity.not-confirmed</c> when it does not confirm one.</summary>
    Task<Result<ProvenPerson>> PersonAsync(PersonAnswer answer, CancellationToken cancellationToken);
}

/// <summary>The refusals of confirming an identity (<see cref="IIdentityConfirmation"/>).</summary>
internal static class PersonErrors
{
    public static readonly Error Unavailable = Error.Conflict("identity.unavailable");

    /// <summary>The site does not offer to show a confirmed name (it was switched off while the page was open).</summary>
    public static readonly Error NameUnavailable = Error.Conflict("identity.name-unavailable");
    public static readonly Error ConfirmedAlready = Error.Conflict("identity.confirmed-already");
    public static readonly Error Limit = new(ErrorKind.TooManyRequests, "identity.limit");
    public static readonly Error AttemptInvalid = Error.Validation("identity.attempt-invalid");
    public static readonly Error NotConfirmed = Error.Conflict("identity.not-confirmed");
    public static readonly Error OtherAccount = Error.Conflict("identity.other-account");

    /// <summary>Under 18: refused, and nothing about the person is kept.</summary>
    public static readonly Error Underage = Error.Conflict("identity.underage");

    /// <summary>An administrator's errors (confirming by hand): the code is no personal code, the account is confirmed, or not by hand.</summary>
    public static readonly Error CodeInvalid = Error.Validation("identity.code-invalid", "personalCode");
    public static readonly Error AccountConfirmed = Error.Conflict("identity.account-confirmed");
    public static readonly Error NotByHand = Error.Conflict("identity.not-by-hand");

    /// <summary>Replacing a representative's lost passkey.</summary>
    public static readonly Error NothingToProve = Error.Conflict("identity.nothing-to-prove");
    public static readonly Error ConfirmFirst = Error.Conflict("identity.confirm-first");
    public static readonly Error OtherPerson = Error.Conflict("identity.other-person");
    public static readonly Error AccountNotConfirmed = Error.Conflict("identity.account-not-confirmed");
    public static readonly Error PasskeyCodeInvalid = Error.Validation("identity.passkey-code-invalid", "code");
}

internal sealed class NoPersonProvider : IPersonProvider
{
    public bool IsConfigured => false;

    public bool IsInvented => false;

    public Task<Result<Uri>> AddressAsync(PersonRequest request, CancellationToken cancellationToken) =>
        Task.FromResult<Result<Uri>>(PersonErrors.Unavailable);

    public Task<Result<ProvenPerson>> PersonAsync(PersonAnswer answer, CancellationToken cancellationToken) =>
        Task.FromResult<Result<ProvenPerson>>(PersonErrors.Unavailable);
}
