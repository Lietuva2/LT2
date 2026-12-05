using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lt2.Identity.Domain;
using Lt2.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Lt2.Identity.Application.Pledges;

/// <summary>
/// Paysera Checkout's settings (design 8.30.5): the project's OAuth client (an order goes to the client's own project). Configured only on a host that takes payments
/// (the web); empty, nothing offers paying through Paysera and the webhook refuses everything.
/// </summary>
internal static class PayseraConfiguration
{
    public const string ClientId = "Paysera:ClientId";
    public const string ClientSecret = "Paysera:ClientSecret";

    /// <summary>The one host the API is reached at; added to the outbound allowlist only when configured (design 6.4).</summary>
    public const string Host = "api.paysera.com";

    public const string HttpClientName = "paysera";

    /// <summary>Whether the client and its secret are set; the project is the one the client belongs to (Paysera's default).</summary>
    public static bool IsConfigured(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return !string.IsNullOrWhiteSpace(configuration[ClientId])
            && !string.IsNullOrWhiteSpace(configuration[ClientSecret]);
    }

    /// <summary>
    /// Whether paying through Paysera is offered, for a host that only links to it (the worker's monthly emails): the client
    /// is set; the secret stays with the web host.
    /// </summary>
    public static bool IsOffered(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return !string.IsNullOrWhiteSpace(configuration[ClientId]);
    }
}

/// <summary>An order Paysera made and the address its page pays it at.</summary>
internal sealed record ProviderPayment(string OrderId, string PaymentUrl);

/// <summary>
/// Who pays, filled in on Paysera's page so the payer need not type it (owner, 2026-12-05): a signed-in member's account address
/// and display name; nothing for a visitor, since anyone holding a pledge's code could otherwise see its address there.
/// </summary>
internal sealed record PaymentPayer(string? Name, string? Email)
{
    public static readonly PaymentPayer None = new(null, null);
}

/// <summary>What Paysera says was paid on an order, in cents.</summary>
internal sealed record ProviderOrder(string OrderId, string Reference, long AmountPaid);

/// <summary>The payment provider (design 8.30.5): Paysera's API, or none when not configured. Faked in tests.</summary>
internal interface IPaymentProvider
{
    bool IsConfigured { get; }

    /// <summary>The key the webhook's signature is made with (the client secret); null when not configured.</summary>
    string? WebhookSecret { get; }

    Task<Result<ProviderPayment>> CreateAsync(string reference, long cents, PaymentAddresses urls, PaymentPayer payer, CancellationToken cancellationToken);

    Task<Result<ProviderOrder>> OrderAsync(string orderId, CancellationToken cancellationToken);
}

internal sealed class NoPaymentProvider : IPaymentProvider
{
    public bool IsConfigured => false;

    public string? WebhookSecret => null;

    public Task<Result<ProviderPayment>> CreateAsync(string reference, long cents, PaymentAddresses urls, PaymentPayer payer, CancellationToken cancellationToken) =>
        Task.FromResult<Result<ProviderPayment>>(PayseraProvider.Unavailable);

    public Task<Result<ProviderOrder>> OrderAsync(string orderId, CancellationToken cancellationToken) =>
        Task.FromResult<Result<ProviderOrder>>(PayseraProvider.Unavailable);
}

/// <summary>
/// Paysera Checkout's REST API (<c>https://api.paysera.com</c>): an access token by client credentials, kept for its lifetime
/// less a minute; an order (<c>POST /merchant-order/integration/v1/orders</c>) and its payment link
/// (<c>POST /checkout-payment-link/integration/v1/payment-links</c>); an order read back (<c>GET …/orders/{id}</c>). Sends a
/// signed-in member's name and address as the payer (<see cref="PaymentPayer"/>), nothing else about a payer. Never logs a token, the secret or an answer's body.
/// </summary>
internal sealed class PayseraProvider(IHttpClientFactory clients, IConfiguration configuration, TimeProvider clock, ILogger<PayseraProvider> logger) : IPaymentProvider, IDisposable
{
    internal static readonly Error Unavailable = Error.Conflict("pledge.payment-unavailable");

    private static readonly Uri Base = new("https://" + PayseraConfiguration.Host + "/");

    private readonly SemaphoreSlim _tokenGate = new(1, 1);
    private string? _token;
    private DateTimeOffset _tokenUntil;

    public bool IsConfigured => PayseraConfiguration.IsConfigured(configuration);

    public void Dispose() => _tokenGate.Dispose();

    public string? WebhookSecret => IsConfigured ? configuration[PayseraConfiguration.ClientSecret] : null;

    public async Task<Result<ProviderPayment>> CreateAsync(string reference, long cents, PaymentAddresses urls, PaymentPayer payer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(urls);
        try
        {
            var order = await SendAsync(HttpMethod.Post, "merchant-order/integration/v1/orders", new JsonObject
            {
                ["redirect_urls"] = new JsonObject { ["success_url"] = urls.Success, ["failure_url"] = urls.Failure, ["cancel_url"] = urls.Failure, ["callback_url"] = urls.Callback },
                ["purchase"] = new JsonObject { ["reference"] = reference, ["amount"] = cents, ["currency"] = "EUR" },
            }, cancellationToken);
            var orderId = order?["order_id"]?.GetValue<string>() ?? order?["id"]?.GetValue<string>();
            if (string.IsNullOrEmpty(orderId))
            {
                logger.LogError("Paysera answered an order without its identifier");
                return Unavailable;
            }

            var link = await SendAsync(HttpMethod.Post, "checkout-payment-link/integration/v1/payment-links", new JsonObject
            {
                ["order_id"] = orderId,
                ["name"] = "Parama VšĮ LT2.0",
                ["lifetime"] = PaymentRules.LinkLifetimeSeconds,
                ["experience"] = new JsonObject { ["language"] = "lt" },
                ["purchase"] = new JsonObject { ["amount"] = cents },
                ["payer_information"] = Payer(payer),
            }, cancellationToken);
            var url = link?["payment_URL"]?.GetValue<string>();
            if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps)
            {
                logger.LogError("Paysera answered a payment link without an https address");
                return Unavailable;
            }

            return new ProviderPayment(orderId, url);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogError("Paysera could not make an order: {Error}", e.GetType().Name);
            return Unavailable;
        }
    }

    /// <summary>Paysera's <c>payer_information</c>: the name (at most 150 characters) and the address, each only when known.</summary>
    private static JsonObject? Payer(PaymentPayer payer)
    {
        var name = string.IsNullOrWhiteSpace(payer.Name) ? null : payer.Name.Trim();
        var email = string.IsNullOrWhiteSpace(payer.Email) ? null : payer.Email.Trim();
        if (name is null && email is null)
        {
            return null;
        }

        var information = new JsonObject();
        if (name is not null)
        {
            information["name"] = name.Length > 150 ? name[..150] : name;
        }

        if (email is not null)
        {
            information["email"] = email;
        }

        return information;
    }

    public async Task<Result<ProviderOrder>> OrderAsync(string orderId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(orderId);
        try
        {
            var order = await SendAsync(HttpMethod.Get, "merchant-order/integration/v1/orders/" + Uri.EscapeDataString(orderId), null, cancellationToken);
            var paid = order?["amount_paid"]?.GetValue<long>();
            var reference = order?["reference"]?.GetValue<string>() ?? order?["merchant_order_id"]?.GetValue<string>()
                ?? order?["purchase"]?["reference"]?.GetValue<string>();
            if (paid is null || reference is null)
            {
                logger.LogError("Paysera answered an order without its paid amount or reference");
                return Unavailable;
            }

            return new ProviderOrder(orderId, reference, paid.Value);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException or FormatException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogError("Paysera could not read an order: {Error}", e.GetType().Name);
            return Unavailable;
        }
    }

    private async Task<JsonNode?> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken ct)
    {
        var client = clients.CreateClient(PayseraConfiguration.HttpClientName);
        using var request = new HttpRequestMessage(method, new Uri(Base, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(client, ct));
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("lt"));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            if ((int)response.StatusCode == 401)
            {
                _token = null;
            }

            throw new HttpRequestException("Paysera answered " + (int)response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<JsonNode>(ct);
    }

    private async Task<string> TokenAsync(HttpClient client, CancellationToken ct)
    {
        await _tokenGate.WaitAsync(ct);
        try
        {
            if (_token is not null && clock.GetUtcNow() < _tokenUntil)
            {
                return _token;
            }

            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = configuration[PayseraConfiguration.ClientId]!,
                ["client_secret"] = configuration[PayseraConfiguration.ClientSecret]!,
            });
            using var response = await client.PostAsync(new Uri(Base, "auth/realms/Paysera/protocol/openid-connect/token"), form, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException("Paysera's token answered " + (int)response.StatusCode);
            }

            var answer = await response.Content.ReadFromJsonAsync<JsonNode>(ct);
            _token = answer?["access_token"]?.GetValue<string>() ?? throw new InvalidOperationException("No access token");
            var seconds = answer["expires_in"]?.GetValue<int>() ?? 300;
            _tokenUntil = clock.GetUtcNow().AddSeconds(Math.Max(30, seconds - 60));
            return _token;
        }
        finally
        {
            _tokenGate.Release();
        }
    }
}
