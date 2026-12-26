using System.Reflection;
using Bunit;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Digests;
using Lt2.Api.Contracts.Organisations;
using Lt2.Web.Client;
using Lt2.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>Design 6.6, 8.19.2: the note under a side's number on the moderators' screen of the summaries.</summary>
public sealed class DigestModerationPageTests : BunitContext
{
    private static readonly Guid Run = Guid.Parse("00000000-0000-4000-8000-000000000001");
    private static readonly Guid Record = Guid.Parse("00000000-0000-4000-8000-000000000002");

    private readonly ApiFake _digests;

    public DigestModerationPageTests()
    {
        Services.AddLocalization();
        Services.AddLt2ClientComponents();
        MeFakes.Add(Services);
        Services.AddSingleton(DispatchProxy.Create<Lt2.Api.Contracts.Auth.IAuthApi, ApiFake>());
        Services.AddSingleton(DispatchProxy.Create<Lt2.Api.Contracts.Appeals.IAppealsApi, ApiFake>());
        Services.AddSingleton(DispatchProxy.Create<Lt2.Api.Contracts.Appeals.IModerationApi, ApiFake>());
        Services.AddSingleton(DispatchProxy.Create<IOrganisationModerationApi, ApiFake>());
        var digests = DispatchProxy.Create<IDigestsApi, ApiFake>();
        _digests = (ApiFake)(object)digests;
        Services.AddSingleton(digests);
        AddAuthorization().SetAuthorized("moderatorius@pavyzdys.test");
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(1_240, true)]
    public void A_bill_closed_since_the_preparation_has_the_older_accounts_when_no_confirmed_persons_are_said(int? confirmed, bool said)
    {
        var item = new DigestReviewItemResponse(Record, "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", null, null, 6_800, 6_100, 4_280, 3_900, null, null, Held: false, Gone: true, [])
        {
            ForConfirmed = confirmed,
        };
        var day = new DateOnly(2026, 12, 28);
        _digests.On("GetModerationAsync", ApiResult<DigestModerationResponse>.Ok(new DigestModerationResponse("automatic", "automatic", null,
            [new DigestReviewRunResponse(Run, DigestKinds.Weekly, day, null, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "prepared", 0, null, null, null, [item])])));

        var numbers = Render<DigestModeration>().Find($"#digmod-numbers-{Run}-{Record}").TextContent;

        numbers.Contains("patvirtintų asmenų", StringComparison.Ordinal).ShouldBe(said);
        numbers.Contains("senesnės nei 30 d.", StringComparison.Ordinal).ShouldBe(!said);
    }
}
