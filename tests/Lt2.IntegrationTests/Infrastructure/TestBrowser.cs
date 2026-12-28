using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Auth;
using Lt2.Api.Contracts.Me;

namespace Lt2.IntegrationTests.Infrastructure;

/// <summary>
/// Behaves like the WebAssembly client: fetches an antiforgery token and sends it in the header with every
/// state-changing call. A token is bound to who is signed in, so a browser that keeps its own cookies (<see cref="Lt2Factory.NewBrowser"/>)
/// keeps its token while its cookies stay the same and fetches a new one when they change (a sign-in, a sign-out, a session
/// refreshed) or when a write it sent with the kept token is refused as <c>antiforgery.invalid</c> (the session ended on the
/// server): then it fetches a fresh token and sends the write once more. A write refused with a token fetched for it is
/// answered as it is, so the product's check is never worked around. A browser over cookies the test holds fetches a token
/// for every call. A registration or a code request that carries no proof of work (`BotCheck` is `null`) gets a solved one
/// first (design 6.4, <see cref="BotCheckSteps"/>), as the page's script does; a test of the refusal sends `BotCheck = ""` or a
/// raw string body.
/// </summary>
public sealed class TestBrowser(HttpClient client, Lt2Factory factory, CookieContainer? cookies = null) : IDisposable
{
    private static readonly Uri Site = new(Lt2Factory.Origin);

    private (string Cookies, string Token)? _kept;

    public HttpClient Client { get; } = client;

    /// <summary>Fetches a new antiforgery token (and with it the antiforgery cookie), as the page does.</summary>
    public async Task<string> AntiforgeryTokenAsync()
    {
        var response = await Client.GetFromJsonAsync<AntiforgeryTokenResponse>(ApiRoutes.Auth.Antiforgery);
        var token = response!.Token;
        _kept = cookies is null ? null : (cookies.GetCookieHeader(Site), token);
        return token;
    }

    /// <summary>The kept token while the cookies are the ones it was fetched with, else a fresh one; whether it was kept.</summary>
    private async Task<(string Token, bool Kept)> TokenAsync()
    {
        if (cookies is not null && _kept is { } kept && kept.Cookies == cookies.GetCookieHeader(Site))
        {
            return (kept.Token, true);
        }

        return (await AntiforgeryTokenAsync(), false);
    }

    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string uri, object? body = null, bool antiforgery = true, Action<HttpRequestMessage>? prepare = null)
    {
        body = await this.WithBotCheckAsync(body);
        if (!antiforgery)
        {
            using var plain = Request(method, uri, body, token: null, prepare);
            return await Client.SendAsync(plain);
        }

        var (token, kept) = await TokenAsync();
        using (var request = Request(method, uri, body, token, prepare))
        {
            var response = await Client.SendAsync(request);
            if (!kept || !await IsAntiforgeryRefusalAsync(response))
            {
                return response;
            }

            response.Dispose();
        }

        _kept = null;
        using var again = Request(method, uri, body, await AntiforgeryTokenAsync(), prepare);
        return await Client.SendAsync(again);
    }

    private static HttpRequestMessage Request(HttpMethod method, string uri, object? body, string? token, Action<HttpRequestMessage>? prepare)
    {
        var request = new HttpRequestMessage(method, uri);
        if (body is not null)
        {
            request.Content = body is string raw
                ? new StringContent(raw, System.Text.Encoding.UTF8, "application/json")
                : JsonContent.Create(body, body.GetType(), options: JsonSerializerOptions.Web);
        }

        if (token is not null)
        {
            request.Headers.Add(ApiHeaders.Antiforgery, token);
        }

        prepare?.Invoke(request);
        return request;
    }

    private static async Task<bool> IsAntiforgeryRefusalAsync(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.Forbidden || response.Content.Headers.ContentType?.MediaType != "application/problem+json")
        {
            return false;
        }

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.TryGetProperty("code", out var code) && code.GetString() == "antiforgery.invalid";
    }

    public Task<HttpResponseMessage> PostAsync(string uri, object? body = null, bool antiforgery = true) =>
        SendAsync(HttpMethod.Post, uri, body, antiforgery);

    /// <summary>Registers (a pending account) with the trial invitation and returns the emailed code.</summary>
    public async Task<string> RegisterAsync(string email, string? invitation = TestData.Invitation)
    {
        using var response = await PostAsync(ApiRoutes.Auth.Code, new RequestCodeRequest { Email = email, InvitationCode = invitation });
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        return await factory.LatestCodeAsync(email) ?? throw new InvalidOperationException("No code was written to the outbox.");
    }

    /// <summary>
    /// A new address goes as far as an invitation code that does not work (or none, while one is needed) lets it: the request is
    /// answered as ever, the code signs in, and the completion is refused with <paramref name="problem"/> (design 6.2).
    /// </summary>
    public async Task RegistrationIsRefusedAsync(string? invitation, string problem)
    {
        var email = TestData.Email();
        await SignInWithCodeAsync(email, await RegisterAsync(email, invitation));
        using var completed = await SendAsync(
            HttpMethod.Put,
            ApiRoutes.Me.Registration,
            new CompleteRegistrationRequest { ConfirmsAdult = true, AcceptsTerms = true, InvitationCode = invitation });
        await completed.ShouldBeProblemAsync(HttpStatusCode.BadRequest, problem);
    }

    /// <summary>Signs in with the newest code emailed to <paramref name="email"/>.</summary>
    public async Task SignInWithCodeAsync(string email, string? code = null)
    {
        code ??= await factory.LatestCodeAsync(email) ?? throw new InvalidOperationException("No code in the outbox.");
        using var response = await PostAsync(ApiRoutes.Auth.SignIn, new SignInRequest { Email = email, Code = code });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Completes the signed-in pending registration (design 6.2).</summary>
    public async Task CompleteRegistrationAsync(string? displayName = null)
    {
        using var response = await SendAsync(
            HttpMethod.Put,
            ApiRoutes.Me.Registration,
            new CompleteRegistrationRequest { DisplayName = displayName, ConfirmsAdult = true, AcceptsTerms = true });
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Registers, signs in with the code and, unless told otherwise, completes the registration; returns the address.</summary>
    public async Task<string> RegisterAndSignInAsync(string? email = null, bool complete = true)
    {
        email ??= TestData.Email();
        var code = await RegisterAsync(email);
        await SignInWithCodeAsync(email, code);
        if (complete)
        {
            await CompleteRegistrationAsync();
        }

        return email;
    }

    public void Dispose() => Client.Dispose();
}

public static class FactoryExtensions
{
    /// <summary>The code in the newest sign-in email waiting in the outbox for <paramref name="email"/>.</summary>
    public static Task<string?> LatestCodeAsync(this Lt2Factory factory, string email) =>
        factory.Database.ScalarAsync<string>(
            "SELECT payload->>'code' FROM notify.outbox WHERE kind = 'email.sign-in-code' AND payload->>'to' = @to ORDER BY created_at DESC, id DESC LIMIT 1",
            ("to", email));

    public static Task<long> OutboxCountAsync(this Lt2Factory factory, string email) =>
        factory.Database.ScalarAsync<long>(
            "SELECT count(*) FROM notify.outbox WHERE payload->>'to' = @to",
            ("to", email));

    /// <summary>
    /// How many codes were issued and emailed to the account (the two are written together), the replaced ones too: a replaced
    /// code's unsent email is taken out of the outbox (design 6.8), so the outbox does not tell. Rows a test wrote itself have an
    /// empty hash and do not count.
    /// </summary>
    public static Task<long> CodesSentAsync(this Lt2Factory factory, string email) =>
        factory.Database.ScalarAsync<long>(
            "SELECT count(*) FROM identity.sign_in_code c JOIN identity.\"user\" u ON u.id = c.user_id WHERE u.email = @e AND c.code_hash <> '\\x00'::bytea",
            ("e", email));

    public static async Task<JsonElement> ProblemAsync(this HttpResponseMessage response)
    {
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");

        // Read the buffered text, not the stream: the body may already have been read (for an assertion message) and
        // ReadFromJsonAsync would dispose the buffered stream, so a second read would fail.
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    public static async Task ShouldBeProblemAsync(this HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync());
        var problem = await response.ProblemAsync();
        problem.GetProperty("code").GetString().ShouldBe(code);
        problem.GetProperty("status").GetInt32().ShouldBe((int)status);
    }
}
