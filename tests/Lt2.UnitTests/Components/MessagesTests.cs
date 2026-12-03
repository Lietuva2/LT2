using Bunit;
using Lt2.Web.Client.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>Design 8.16.6: what an action says floats at the bottom of the window, or stays in place when asked.</summary>
public sealed class MessagesTests : BunitContext
{
    public MessagesTests() => Services.AddLocalization();

    [Fact]
    public void A_confirmation_floats_in_a_status_region_with_a_close_button()
    {
        var note = Render<Messages>(p => p.Add(m => m.Info, "Išsaugota."));
        var toast = note.Find(".toasts .live[role=status] .toast.note--quiet");
        toast.TextContent.ShouldBe("Išsaugota.");
        toast.QuerySelector("button.toast__close")!.GetAttribute("aria-label").ShouldBe("Uždaryti pranešimą");
    }

    [Fact]
    public void An_error_floats_as_an_alert()
    {
        var note = Render<Messages>(p => p.Add(m => m.Message, "Klaida"));
        note.Find(".toasts .toast.note[role=alert]").TextContent.ShouldBe("Klaida");
    }

    [Fact]
    public void The_close_button_hides_the_note_and_a_new_one_shows_again()
    {
        var note = Render<Messages>(p => p.Add(m => m.Info, "Išsaugota."));
        note.Find(".toast__close").Click();
        note.FindAll(".toast").ShouldBeEmpty();
        note.Find(".live[role=status]").ShouldNotBeNull("the region stays, so the next note is announced");

        note.Render(p => p.Add(m => m.Info, "Išsaugota: Riba."));
        note.Find(".toast").TextContent.ShouldBe("Išsaugota: Riba.");
    }

    [Fact]
    public void An_inline_note_stays_where_it_stands_without_a_close_button()
    {
        var note = Render<Messages>(p => p.Add(m => m.Inline, true).Add(m => m.Info, "Paslėpta.").Add(m => m.Message, "Klaida"));
        note.FindAll(".toasts").ShouldBeEmpty();
        note.FindAll(".toast__close").ShouldBeEmpty();
        note.Find(".live[role=status] .note--quiet").TextContent.ShouldBe("Paslėpta.");
        note.Find(".note[role=alert]").TextContent.ShouldBe("Klaida");
    }

    [Fact]
    public void A_confirmation_stays_six_seconds_and_longer_for_a_longer_text()
    {
        Messages.Stays("").ShouldBe(TimeSpan.FromSeconds(6));
        Messages.Stays("Išsaugota.").ShouldBeGreaterThan(TimeSpan.FromSeconds(6));
        Messages.Stays(new string('a', 150)).ShouldBe(TimeSpan.FromSeconds(15));
    }
}
