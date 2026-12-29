using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lt2.Identity.Domain;
using Lt2.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Lt2.Identity.Application.Confirmation;

/// <summary>
/// The settings of Authentigate (design 6.2), SK ID Solutions' OpenID Connect service over Smart-ID and Mobile-ID: the address
/// (<c>https://id.authentigate.eu</c>, or <c>https://oidc.demo.sk.ee</c> for its test persons), and the client SK gave. All three set
/// turn it on; empty, nothing offers it.
/// </summary>
internal static class AuthentigateConfiguration
{
    public const string Authority = "Authentigate:Authority";
    public const string ClientId = "Authentigate:ClientId";
    public const string ClientSecret = "Authentigate:ClientSecret";

    public const string HttpClientName = "authentigate";

    /// <summary>Whether the address, the client and its secret are set; throws for an address that is not https, so the host does not start.</summary>
    public static bool IsConfigured(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration[Authority]) || string.IsNullOrWhiteSpace(configuration[ClientId]) || string.IsNullOrWhiteSpace(configuration[ClientSecret]))
        {
            return false;
        }

        return AddressOf(configuration).Scheme == Uri.UriSchemeHttps ? true : throw new InvalidOperationException(Authority + " must be an https address.");
    }

    public static Uri AddressOf(IConfiguration configuration) => new(configuration[Authority]!.Trim().TrimEnd('/') + "/", UriKind.Absolute);
}

/// <summary>
/// Smart-ID and Mobile-ID of Lithuania through Authentigate: the authorization code flow with PKCE, the client's secret and a
/// signed answer (<c>id_token</c>), whose signature, issuer, audience, time and nonce are checked. Asks for the personal code, the
/// country that issued it and whether the person is 18, never the birth date, and for the name only when the person asked to show it. Logs no code, token or answer.
/// </summary>
internal sealed class AuthentigateProvider : IPersonProvider
{
    private const string Claims = "https://id.authentigate.eu/claims/";
    private const string PersonalCode = "personal_code";
    private const string Country = "personal_code_country";
    private const string AgeOver = "age_over";

    /// <summary>The certificate's names: the provider takes these two under their standard names only.</summary>
    private const string GivenName = "given_name";
    private const string FamilyName = "family_name";

    private readonly IHttpClientFactory _clients;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AuthentigateProvider> _logger;
    private readonly ConfigurationManager<OpenIdConnectConfiguration> _discovery;

    public AuthentigateProvider(IHttpClientFactory clients, IConfiguration configuration, ILogger<AuthentigateProvider> logger)
    {
        _clients = clients;
        _configuration = configuration;
        _logger = logger;

        // The provider's own description of itself, its addresses and its signing keys, kept and read again by the library.
        _discovery = new ConfigurationManager<OpenIdConnectConfiguration>(
            new Uri(AuthentigateConfiguration.AddressOf(configuration), ".well-known/openid-configuration").AbsoluteUri,
            new OpenIdConnectConfigurationRetriever(),
            new Documents(clients));
    }

    public bool IsConfigured => true;

    public bool IsInvented => false;

    public async Task<Result<Uri>> AddressAsync(PersonRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            var provider = await _discovery.GetConfigurationAsync(cancellationToken);
            var parameters = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["response_type"] = "code",
                ["client_id"] = _configuration[AuthentigateConfiguration.ClientId]!,
                ["redirect_uri"] = request.ReturnAddress,
                ["scope"] = $"openid {Claims}{PersonalCode} {Claims}{Country} {Claims}{AgeOver}" + (request.WithName ? $" {GivenName} {FamilyName}" : ""),
                ["age_comparator"] = PersonConfirmationRules.AdultAge.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["state"] = request.State,
                ["nonce"] = request.Nonce,
                ["code_challenge"] = request.CodeChallenge,
                ["code_challenge_method"] = "S256",
                ["acr_values"] = "sid_lt mid_lt",
                ["ui_locales"] = "lt",
            };
            var query = string.Join('&', parameters.Select(p => p.Key + "=" + Uri.EscapeDataString(p.Value)));
            var page = new Uri(provider.AuthorizationEndpoint, UriKind.Absolute);
            if (page.Scheme == Uri.UriSchemeHttps)
            {
                return new Uri(page.AbsoluteUri + "?" + query);
            }

            Failed("its page is not https");
            return PersonErrors.Unavailable;
        }
        catch (Exception e) when (IsProviderFault(e, cancellationToken))
        {
            Failed(e.GetType().Name);
            return PersonErrors.Unavailable;
        }
    }

    public async Task<Result<ProvenPerson>> PersonAsync(PersonAnswer answer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(answer);
        try
        {
            var provider = await _discovery.GetConfigurationAsync(cancellationToken);
            if (await TokenAsync(provider, answer, cancellationToken) is not { } token)
            {
                return PersonErrors.NotConfirmed;
            }

            var validated = await ValidateAsync(provider, token);
            if (validated.Exception is SecurityTokenSignatureKeyNotFoundException)
            {
                // The provider may have changed its keys since they were read.
                _discovery.RequestRefresh();
                validated = await ValidateAsync(await _discovery.GetConfigurationAsync(cancellationToken), token);
            }

            if (!validated.IsValid || validated.SecurityToken is not JsonWebToken signed)
            {
                return Failed("its answer did not pass the checks: " + validated.Exception?.GetType().Name);
            }

            if (!signed.TryGetPayloadValue<string>("nonce", out var nonce) || !Same(nonce, answer.Nonce))
            {
                return Failed("its answer is for another request");
            }

            using var payload = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(signed.EncodedPayload));
            var code = Text(Find(payload.RootElement, PersonalCode));
            var country = Text(Find(payload.RootElement, Country));
            if (code is null || country is null)
            {
                return Failed("its answer has no personal code");
            }

            return Truth(Find(payload.RootElement, AgeOver)) is { } adult
                ? new ProvenPerson(country, code, adult)
                {
                    Name = answer.WithName
                        ? ProfileRules.ConfirmedName(Text(Find(payload.RootElement, GivenName)), Text(Find(payload.RootElement, FamilyName)))
                        : null,
                }
                : Failed("its answer does not say whether the person is 18");
        }
        catch (Exception e) when (IsProviderFault(e, cancellationToken))
        {
            return Failed(e.GetType().Name);
        }
    }

    /// <summary>The one-time code exchanged for the signed answer; null when the provider refused it.</summary>
    private async Task<string?> TokenAsync(OpenIdConnectConfiguration provider, PersonAnswer answer, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(provider.TokenEndpoint, UriKind.Absolute));
        var credentials = Uri.EscapeDataString(_configuration[AuthentigateConfiguration.ClientId]!) + ":" + Uri.EscapeDataString(_configuration[AuthentigateConfiguration.ClientSecret]!.Trim());
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials)));
        request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = answer.Code,
            ["code_verifier"] = answer.CodeVerifier,
            ["redirect_uri"] = answer.ReturnAddress,
        });
        using var client = _clients.CreateClient(AuthentigateConfiguration.HttpClientName);
        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            Failed("its token address answered " + (int)response.StatusCode);
            return null;
        }

        using var body = await response.Content.ReadFromJsonAsync<JsonDocument>(ct);
        return body is not null && body.RootElement.TryGetProperty("id_token", out var token) ? token.GetString() : null;
    }

    private Task<TokenValidationResult> ValidateAsync(OpenIdConnectConfiguration provider, string token) =>
        new JsonWebTokenHandler { MapInboundClaims = false }.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = provider.Issuer,
            ValidAudience = _configuration[AuthentigateConfiguration.ClientId],
            IssuerSigningKeys = provider.SigningKeys,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.RsaSsaPssSha256, SecurityAlgorithms.EcdsaSha256],
            ClockSkew = TimeSpan.FromMinutes(2),
        });

    /// <summary>
    /// A claim by its short name or by its full address, in the token itself or in one of its maps: the documentation puts the
    /// person's claims in a map (<c>attributes</c>) and names them by their addresses.
    /// </summary>
    private static JsonElement? Find(JsonElement token, string name)
    {
        foreach (var property in token.EnumerateObject())
        {
            if (property.Name == name || property.Name == Claims + name)
            {
                return property.Value;
            }
        }

        foreach (var map in token.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Object))
        {
            if (Find(map.Value, name) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static string? Text(JsonElement? value) =>
        value is { ValueKind: JsonValueKind.String } text && !string.IsNullOrWhiteSpace(text.GetString()) ? text.GetString() : null;

    private static bool? Truth(JsonElement? value) => value switch
    {
        { ValueKind: JsonValueKind.True } => true,
        { ValueKind: JsonValueKind.False } => false,
        { ValueKind: JsonValueKind.String } text => text.GetString()?.ToUpperInvariant() switch { "YES" or "TRUE" => true, "NO" or "FALSE" => false, _ => null },
        _ => null,
    };

    private static bool Same(string? a, string b) =>
        a is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    /// <summary>What goes wrong at the provider or on the way to it, never this request's own cancellation. The library wraps its reads in <see cref="InvalidOperationException"/>.</summary>
    private static bool IsProviderFault(Exception e, CancellationToken ct) =>
        !ct.IsCancellationRequested
        && (e is HttpRequestException or JsonException or InvalidOperationException or IOException or ArgumentException or FormatException or TaskCanceledException);

    private Error Failed(string why)
    {
        _logger.LogError("Authentigate confirmed nobody: {Reason}", why);
        return PersonErrors.NotConfirmed;
    }

    /// <summary>The provider's documents read through the allowlisted client; https only.</summary>
    private sealed class Documents(IHttpClientFactory clients) : IDocumentRetriever
    {
        public async Task<string> GetDocumentAsync(string address, CancellationToken cancel)
        {
            using var client = clients.CreateClient(AuthentigateConfiguration.HttpClientName);
            return await new HttpDocumentRetriever(client) { RequireHttps = true }.GetDocumentAsync(address, cancel);
        }
    }
}
