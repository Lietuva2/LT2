using Lt2.Notifications;
using Lt2.Notifications.Outbox;
using Lt2.Notifications.Templates;
using Lt2.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Lt2.UnitTests;

/// <summary>Design 6.8: the outbox row's recipient, by which the outbox forgets an address, is written with the message.</summary>
public sealed class OutboxRecipientTests
{
    [Fact]
    public void The_recipient_is_the_payloads_to_trimmed_and_in_lower_case()
    {
        var message = OutboxMessage.Create(MessageKinds.SignInCodeEmail, new { To = " Ruta.Mockute@Pavyzdys.TEST ", Code = "123456" });
        OutboxWriter.RecipientOf(message).ShouldBe("ruta.mockute@pavyzdys.test");
    }

    [Fact]
    public void A_message_without_an_address_has_no_recipient()
    {
        OutboxWriter.RecipientOf(OutboxMessage.Create("event.example", new { BillNumber = "XVP-0412" })).ShouldBeNull();
        OutboxWriter.RecipientOf(OutboxMessage.Create("event.example", new { To = (string?)null })).ShouldBeNull();
    }

    /// <summary>Design 6.2: a new kind of notice in the rhythm goes after a changed address like the others.</summary>
    [Fact]
    public void Every_notice_of_the_rhythm_goes_after_a_changed_address()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddNotificationsModule(new ConfigurationBuilder().Build());
        services.AddNotificationsDispatcher(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();
        OutboxWriter.KindsFollowingTheAddress.ShouldBe(
            [.. provider.GetServices<INoticePart>().Select(p => p.Kind), MessageKinds.GatheredNoticesEmail, MessageKinds.AlertEmail, MessageKinds.AlertTestEmail, MessageKinds.DigestReviewEmail], ignoreOrder: true);
    }
}
