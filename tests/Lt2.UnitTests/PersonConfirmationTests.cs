using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Lt2.Hosting;
using Lt2.Identity.Application.Confirmation;
using Lt2.Identity.Domain;
using Lt2.Identity.Infrastructure;
using Lt2.Web.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Lt2.UnitTests;

/// <summary>Design 6.2, "Confirming identity": its rules, the keyed hash, the providers and what logs keep of an answer. No test asks a real provider.</summary>
public sealed class PersonConfirmationTests
{
    private const string Return = "https://lt2.test/paskyra/tapatybe";
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static IConfiguration Configuration(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(v => v.Key, v => v.Value)).Build();

    [Theory]
    [InlineData(4, 99, true)]
    [InlineData(5, 0, false)]
    [InlineData(0, 100, false)]
    public void A_start_keeps_the_accounts_and_everyones_daily_limit(int mine, int all, bool may) =>
        PersonConfirmationRules.MayStart(mine, all, perAccount: 5, perDay: 100).ShouldBe(may);

    [Fact]
    public void An_attempt_completes_once_in_time_in_its_own_account_and_session()
    {
        var (user, session) = (Guid.NewGuid(), Guid.NewGuid());
        PersonConfirmationAttempt Attempt(DateTimeOffset? used = null) => new() { UserId = user, SessionId = session, ExpiresAt = Now.AddMinutes(1), UsedAt = used };

        PersonConfirmationRules.MayComplete(Attempt(), user, session, Now).ShouldBeTrue();
        PersonConfirmationRules.MayComplete(Attempt(), user, session, Now.AddMinutes(1)).ShouldBeFalse("too late");
        PersonConfirmationRules.MayComplete(Attempt(), Guid.NewGuid(), session, Now).ShouldBeFalse("another account");
        PersonConfirmationRules.MayComplete(Attempt(), user, Guid.NewGuid(), Now).ShouldBeFalse("another session");
        PersonConfirmationRules.MayComplete(Attempt(Now), user, session, Now).ShouldBeFalse("used");
    }

    [Theory]
    [InlineData(false, false, "none")]
    [InlineData(false, true, "email")]
    [InlineData(true, false, "person")]
    [InlineData(true, true, "person")]
    public void The_level_is_the_confirmed_person_else_the_proven_address_else_none(bool confirmed, bool emailProven, string level) =>
        PersonConfirmationRules.LevelOf(confirmed, emailProven).ShouldBe(level);

    [Theory]
    [InlineData("2008-12-24", true)]
    [InlineData("2008-12-25", false)]
    [InlineData("2008-02-29", true)]
    [InlineData("1950-01-01", true)]
    public void Only_someone_who_has_turned_18_is_an_adult(string born, bool adult) =>
        PersonConfirmationRules.IsAdult(DateOnly.Parse(born, System.Globalization.CultureInfo.InvariantCulture), new DateOnly(2026, 12, 24)).ShouldBe(adult);

    /// <summary>The codes are of people born in 1800 and in 2099, so they are nobody's.</summary>
    [Theory]
    [InlineData("18001010007", "2026-12-24", true)]
    [InlineData(" 1800101 0007 ", "2026-12-24", true)]
    [InlineData("18001010035", "2026-12-24", true)]
    [InlineData("59912310001", "2117-12-30", false)]
    [InlineData("59912310001", "2117-12-31", true)]
    [InlineData("59912310001", "2026-12-24", null)]
    [InlineData("18001010008", "2026-12-24", null)]
    [InlineData("1800101000", "2026-12-24", null)]
    [InlineData("98001010007", "2026-12-24", null)]
    [InlineData("18013010007", "2026-12-24", null)]
    [InlineData("1800101000a", "2026-12-24", null)]
    public void A_typed_personal_code_gives_the_same_person_as_the_provider_and_their_age(string typed, string today, bool? adult)
    {
        var person = LithuanianPersonalCode.Person(typed, DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture));

        person?.Adult.ShouldBe(adult!.Value);
        (person is null).ShouldBe(adult is null);
        person?.ShouldBe(new ProvenPerson("LT", typed.Replace(" ", "", StringComparison.Ordinal), adult!.Value));
    }

    [Fact]
    public void The_same_person_has_the_same_hash_however_the_code_is_written_and_another_key_gives_another()
    {
        var keys = new PersonKeys(Configuration((PersonKeys.ConfigurationKey, "raktas-1")));
        var hash = keys.Hash("LT", "39912310000");

        hash.Length.ShouldBe(32);
        keys.Hash("lt", " 3991231-0000 ").ShouldBe(hash);
        keys.Hash("LV", "39912310000").ShouldNotBe(hash);
        new PersonKeys(Configuration((PersonKeys.ConfigurationKey, "raktas-2"))).Hash("LT", "39912310000").ShouldNotBe(hash);
        new PersonKeys(Configuration()).Configured.ShouldBeFalse();
    }

    [Fact]
    public void The_invented_provider_runs_only_where_the_data_is_invented()
    {
        TrialPersonProvider.IsOn(Configuration()).ShouldBeFalse();
        TrialPersonProvider.IsOn(Configuration((TrialPersonProvider.Key, "true"), ("Demo:Allowed", "true"))).ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => TrialPersonProvider.IsOn(Configuration((TrialPersonProvider.Key, "true")))).Message.ShouldContain("Demo:Allowed");
    }

    [Fact]
    public void Nothing_of_a_person_or_an_answer_is_in_their_text_form()
    {
        new ProvenPerson("LT", "39912310000", true).ToString().ShouldBe("ProvenPerson");
        new PersonAnswer(Return, "slaptas", "n", "v").ToString().ShouldBe("PersonAnswer");
        new Lt2.Api.Contracts.Me.IdentityCompleteRequest { Code = "slaptas" }.ToString().ShouldNotContain("slaptas");
    }

    [Theory]
    [InlineData("/paskyra/tapatybe?state=abc-1&code=def%2F2", "/paskyra/tapatybe?state=***&code=***")]
    [InlineData("?code=def&state=abc", "?code=***&state=***")]
    [InlineData("/paskyra/tapatybe/bandymas?state=abc", "/paskyra/tapatybe/bandymas?state=***")]
    [InlineData("/projektai?q=mokestis&rikiuoti=naujausi", "/projektai?q=mokestis&rikiuoti=naujausi")]
    [InlineData("/x?postcode=01103", "/x?postcode=01103")]
    public void Logs_keep_an_address_without_the_providers_answer(string text, string logged) => SecretPaths.Redact(text).ShouldBe(logged);

    [Fact]
    public void The_return_page_reads_both_values_or_nothing()
    {
        var answer = ProviderAnswer.Read(Return + "?code=a%2Bb&state=c-d#x").ShouldNotBeNull();
        (answer.Code, answer.State).ShouldBe(("a+b", "c-d"));
        ProviderAnswer.Read(Return).ShouldBeNull();
        ProviderAnswer.Read(Return + "?error=user_cancel&state=c").ShouldBeNull();
        ProviderAnswer.Read(Return + "?code=a&state=").ShouldBeNull();
        answer.ToString().ShouldNotContain("a+b");
    }

    [Fact]
    public void Authentigate_is_on_only_with_all_three_values_and_an_https_address()
    {
        AuthentigateConfiguration.IsConfigured(Configuration()).ShouldBeFalse();
        AuthentigateConfiguration.IsConfigured(Settings("https://id.test", secret: "")).ShouldBeFalse();
        AuthentigateConfiguration.IsConfigured(Settings("https://id.test")).ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => AuthentigateConfiguration.IsConfigured(Settings("http://id.test")));
    }

    [Fact]
    public async Task Authentigates_page_is_asked_for_the_code_the_country_and_the_age_and_never_for_a_name()
    {
        using var sk = new FakeAuthentigate();
        var address = (await sk.Provider.AddressAsync(new PersonRequest(Return, "st", "no", "ch"), TestContext.Current.CancellationToken)).Value;

        address.GetLeftPart(UriPartial.Path).ShouldBe("https://id.test/authorize");
        var query = Uri.UnescapeDataString(address.Query);
        query.ShouldContain("redirect_uri=" + Return);
        query.ShouldContain("state=st&nonce=no&code_challenge=ch&code_challenge_method=S256");
        query.ShouldContain("acr_values=sid_lt mid_lt");
        query.ShouldContain("claims/personal_code ");
        query.ShouldContain("age_comparator=18");
        query.ShouldNotContain("name");
        query.ShouldNotContain("birth");
    }

    /// <summary>Design 6.2, "Confirmed name": the name is asked for only when the person ticked it, and used only then whatever the answer holds.</summary>
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "Rūta Mockutė")]
    public async Task The_name_is_asked_for_and_taken_only_when_the_person_wants_it_shown(bool withName, string? name)
    {
        using var sk = new FakeAuthentigate { Names = ("RŪTA", "MOCKUTĖ") };
        var address = (await sk.Provider.AddressAsync(new PersonRequest(Return, "st", "no", "ch", withName), TestContext.Current.CancellationToken)).Value;

        Uri.UnescapeDataString(address.Query).Contains("age_over given_name family_name&", StringComparison.Ordinal).ShouldBe(withName);
        (await sk.AnswerAsync(withName)).Value.Name.ShouldBe(name);
    }

    /// <summary>Some people have one name only; an answer with none still confirms the person.</summary>
    [Theory]
    [InlineData("RŪTA", "MOCKUTĖ", "Rūta Mockutė")]
    [InlineData("RŪTA", null, "Rūta")]
    [InlineData(null, "MOCKUTĖ", "Mockutė")]
    [InlineData(null, null, null)]
    public async Task The_name_is_made_of_what_the_answer_holds(string? given, string? family, string? name)
    {
        using var sk = new FakeAuthentigate { Names = (given, family) };
        var person = (await sk.AnswerAsync(withName: true)).Value;
        (person.PersonalCode, person.Name).ShouldBe(("39912310000", name));
    }

    [Fact]
    public async Task A_signed_answer_to_this_request_confirms_the_person()
    {
        using var sk = new FakeAuthentigate();
        var person = (await sk.AnswerAsync()).Value;

        (person.Country, person.PersonalCode, person.Adult).ShouldBe(("LT", "39912310000", true));
        sk.LastForm.ShouldContain("code_verifier=ver");
        sk.LastForm.ShouldNotContain("slaptazodis", customMessage: "the client's secret goes in the header");
    }

    [Theory]
    [InlineData("nonce")]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("expired")]
    [InlineData("key")]
    [InlineData("no-code")]
    [InlineData("no-age")]
    [InlineData("refused")]
    [InlineData("down")]
    public async Task Any_other_answer_confirms_nobody(string fault)
    {
        using var sk = new FakeAuthentigate { Fault = fault };
        (await sk.AnswerAsync()).Error!.Code.ShouldBe("identity.not-confirmed");
    }

    [Fact]
    public async Task The_answer_says_when_the_person_is_under_18()
    {
        using var sk = new FakeAuthentigate { Fault = "under-18" };
        (await sk.AnswerAsync()).Value.Adult.ShouldBeFalse();
    }

    private static IConfiguration Settings(string authority, string secret = "slaptazodis") => Configuration(
        (AuthentigateConfiguration.Authority, authority), (AuthentigateConfiguration.ClientId, "lt2"), (AuthentigateConfiguration.ClientSecret, secret));

    /// <summary>A provider that answers as Authentigate's documentation says, signing with a key of its own.</summary>
    private sealed class FakeAuthentigate : HttpMessageHandler, IHttpClientFactory
    {
        private readonly RSA _key = RSA.Create(2048);
        private readonly RSA _other = RSA.Create(2048);

        public FakeAuthentigate() => Provider = new AuthentigateProvider(this, Settings("https://id.test"), NullLogger<AuthentigateProvider>.Instance);

        public AuthentigateProvider Provider { get; }

        public string Fault { get; init; } = "";

        public (string? Given, string? Family) Names { get; init; }

        public string LastForm { get; private set; } = "";

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        public Task<Lt2.SharedKernel.Result<ProvenPerson>> AnswerAsync(bool withName = false) =>
            Provider.PersonAsync(new PersonAnswer(Return, "kodas", "no", "ver", withName), TestContext.Current.CancellationToken);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/.well-known/openid-configuration":
                    return Json(new
                    {
                        issuer = "https://id.test",
                        authorization_endpoint = "https://id.test/authorize",
                        token_endpoint = "https://id.test/token",
                        jwks_uri = "https://id.test/jwks",
                    });
                case "/jwks":
                    var key = _key.ExportParameters(false);
                    return Json(new { keys = new[] { new { kty = "RSA", kid = "k1", use = "sig", alg = "RS256", n = Base64UrlEncoder.Encode(key.Modulus), e = Base64UrlEncoder.Encode(key.Exponent) } } });
                default:
                    LastForm = await request.Content!.ReadAsStringAsync(cancellationToken);
                    return Fault switch
                    {
                        "down" => throw new HttpRequestException("down"),
                        "refused" => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = "invalid_grant" }) },
                        _ => Json(new { access_token = "x", token_type = "Bearer", id_token = Token() }),
                    };
            }
        }

        private string Token()
        {
            var attributes = new Dictionary<string, object> { ["https://id.authentigate.eu/claims/personal_code_country"] = "LT", ["https://id.authentigate.eu/claims/age_over"] = Fault == "under-18" ? "no" : "yes" };
            if (Fault == "no-age")
            {
                attributes.Remove("https://id.authentigate.eu/claims/age_over");
            }

            if (Fault != "no-code")
            {
                attributes["https://id.authentigate.eu/claims/personal_code"] = "39912310000";
            }

            if (Names.Given is { } given)
            {
                attributes["given_name"] = given;
            }

            if (Names.Family is { } family)
            {
                attributes["family_name"] = family;
            }

            var issued = DateTime.UtcNow.AddHours(Fault == "expired" ? -2 : 0);
            return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Fault == "issuer" ? "https://kitas.test" : "https://id.test",
                Audience = Fault == "audience" ? "kitas" : "lt2",
                IssuedAt = issued,
                NotBefore = issued,
                Expires = issued.AddMinutes(5),
                Claims = new Dictionary<string, object> { ["sub"] = "a", ["nonce"] = Fault == "nonce" ? "kitas" : "no", ["attributes"] = attributes },
                SigningCredentials = new SigningCredentials(new RsaSecurityKey(Fault == "key" ? _other : _key) { KeyId = "k1" }, SecurityAlgorithms.RsaSha256),
            });
        }

        private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _key.Dispose();
                _other.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
