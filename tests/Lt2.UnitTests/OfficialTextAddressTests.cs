using Lt2.Api.Contracts.Appeals;
using Lt2.Appeals.Domain;
using Lt2.SharedKernel;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lt2.UnitTests;

/// <summary>
/// Design 8.13 (decided by the owner on 2026-11-14): the official text's address a moderator records with a description is
/// empty, or an https address whose host is lrs.lt or under it, with no user name or password, at most 500 characters. The
/// form, the endpoint's validator and the module apply the same rule.
/// </summary>
public sealed class OfficialTextAddressTests
{
    private static readonly IStringLocalizer<Lt2.Api.Contracts.ValidationMessages> L = new StringLocalizer<Lt2.Api.Contracts.ValidationMessages>(
        new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance));

    public static TheoryData<string?, bool> Addresses => new()
    {
        { null, true },
        { "", true },
        { "   ", true },
        { "https://lrs.lt", true },
        { "https://lrs.lt/", true },
        { "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/bandymas", true },
        { "https://www.lrs.lt/sip/portal.show?p_r=35403&p_k=1", true },
        { "HTTPS://E-SEIMAS.LRS.LT/portal/legalAct/lt/TAP/bandymas", true },
        { "  https://e-seimas.lrs.lt/bandymas  ", true },
        { "https://e-seimas.lrs.lt:443/bandymas", true },
        { "https://e-seimas.lrs.lt/bandymas#dalis", true },
        { "http://e-seimas.lrs.lt/bandymas", false },
        { "ftp://lrs.lt/bandymas", false },
        { "javascript:alert(1)", false },
        { "//e-seimas.lrs.lt/bandymas", false },
        { "e-seimas.lrs.lt/bandymas", false },
        { "https:e-seimas.lrs.lt/bandymas", false },
        { "https://evil-lrs.lt/", false },
        { "https://lrs.lt.evil.example/", false },
        { "https://lrs.lt@evil.example/", false },
        { "https://user@e-seimas.lrs.lt/", false },
        { "https://user:slaptas@e-seimas.lrs.lt/", false },
        { "https://@e-seimas.lrs.lt/", false },
        { "https://evil.example/?u=lrs.lt", false },
        { "https://evil.example/lrs.lt", false },
        { "https://evil.example\\@e-seimas.lrs.lt/", false },
        { "https://e-seimas.lrs.lt/ bandymas", false },
        { "https://lrs.lt./", false },
        { "https://xlrs.lt/", false },
        { "https://", false },
        { "nuoroda", false },
    };

    [Theory]
    [MemberData(nameof(Addresses))]
    public void Only_an_https_address_on_lrs_lt_or_under_it_without_user_info_is_accepted(string? address, bool accepted)
    {
        OfficialTextAddress.IsAcceptable(address).ShouldBe(accepted);
        (RecordRules.CheckDescriptionUrl(address) is null).ShouldBe(accepted, "the module applies the same rule as the form and the endpoint");
    }

    [Fact]
    public void At_most_500_characters()
    {
        var prefix = "https://e-seimas.lrs.lt/";
        var longest = prefix + new string('a', 500 - prefix.Length);
        OfficialTextAddress.IsAcceptable(longest).ShouldBeTrue();
        OfficialTextAddress.IsAcceptable(longest + "a").ShouldBeFalse();
        RecordRules.CheckDescriptionUrl(longest).ShouldBeNull();
        RecordRules.CheckDescriptionUrl(longest + "a").ShouldBe("description-url.invalid");
        AppealLimits.DescriptionUrlMaxLength.ShouldBe(RecordRules.DescriptionUrlMaxLength);
    }

    [Fact]
    public void A_description_is_made_from_the_explanatory_note_only_when_its_address_is_the_one_the_note_was_read_at()
    {
        const string Note = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/rastas";
        var bill = new BillDocument(BillDocumentKinds.BillText, "Tekstas.", "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/projektas");
        RecordRules.ExplanatoryNoteUrl([new(BillDocumentKinds.ExplanatoryNote, "Raštas.", Note), bill]).ShouldBe(Note);
        RecordRules.ExplanatoryNoteUrl([bill, new(BillDocumentKinds.EarlierExplanatoryNote, "Raštas.", Note)]).ShouldBe(Note);
        RecordRules.ExplanatoryNoteUrl([bill]).ShouldBeNull();
        RecordRules.ExplanatoryNoteUrl([new(BillDocumentKinds.ExplanatoryNote, "Raštas.", "https://pavyzdys.test/rastas")]).ShouldBeNull("the description's address rule refuses it");

        RecordRules.IsFromExplanatoryNote(Note, Note).ShouldBeTrue();
        RecordRules.IsFromExplanatoryNote("https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/isvada", Note).ShouldBeFalse("a conclusion's address has the same form");
        RecordRules.IsFromExplanatoryNote(Note, null).ShouldBeFalse("nobody read the bill's note");
        RecordRules.IsFromExplanatoryNote(null, null).ShouldBeFalse();
    }

    private const string Id = "00000000000000000000000000989101";
    private const string Bill = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/" + Id;

    [Theory]
    [InlineData(Bill, true)]
    [InlineData(Bill + "/", true)]
    [InlineData(Bill + "?jfwid=x", true)]
    [InlineData(Bill + "#p1", true)]
    [InlineData("https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/00000000000000000000000000989102", false)]
    [InlineData("https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/" + Id, false)]
    [InlineData("https://pavyzdys.test/portal/legalAct/lt/TAP/" + Id, false)]
    [InlineData(null, false)]
    public void An_e_seimas_document_is_the_same_with_a_slash_a_query_or_a_fragment_after_its_id(string? address, bool same)
    {
        BillTextAddresses.Same(Bill, address).ShouldBe(same);
        BillTextAddresses.Same(address, Bill).ShouldBe(same);
        var made = new DateTimeOffset(2026, 9, 1, 8, 0, 0, TimeSpan.Zero);
        (DescriptionCheckRules.Of(BillRecordStatuses.Open, "Aprašymas.", made, null, null, null, null, new(Bill, made, address ?? "", made.AddDays(1))) is null).ShouldBe(same);
    }

    [Fact]
    public void The_note_a_description_was_made_from_is_kept_when_a_later_draft_read_another()
    {
        const string A = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/a";
        const string B = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/b";
        const string Conclusion = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/isvada";
        RecordRules.NoteOf(A, A, [B]).ShouldBe(A, "the one kept");
        RecordRules.NoteOf(A + "/", B, [B, A]).ShouldBe(A, "an earlier draft's");
        RecordRules.NoteOf(B, A, [B]).ShouldBe(B);
        RecordRules.NoteOf(A, null, [A]).ShouldBe(A, "the bill had no record when the draft was made");
        RecordRules.IsFromExplanatoryNote(Conclusion, RecordRules.NoteOf(Conclusion, A, [B])).ShouldBeFalse("nobody read it as the note");
        RecordRules.NoteOf(null, null, []).ShouldBeNull();
    }

    [Fact]
    public void An_empty_field_clears_the_address_and_a_filled_one_is_stored_trimmed()
    {
        OfficialTextAddress.Normalise("  ").ShouldBeNull();
        OfficialTextAddress.Normalise(" https://lrs.lt/a ").ShouldBe("https://lrs.lt/a");
        RecordRules.NormaliseDescriptionUrl("").ShouldBeNull();
        RecordRules.NormaliseDescriptionUrl(" https://lrs.lt/a ").ShouldBe("https://lrs.lt/a");
    }

    [Fact]
    public void The_form_says_why_an_address_is_refused_at_its_field()
    {
        var validator = new ModeratorDescriptionRequestValidator(L);
        var refused = validator.Validate(new ModeratorDescriptionRequest
        {
            Description = "Projektas keičia rinkliavas.", Statement = "Pridėtas adresas.", DescriptionUrl = "https://lrs.lt.evil.example/",
        });
        var error = refused.Errors.ShouldHaveSingleItem();
        error.PropertyName.ShouldBe("descriptionUrl");
        error.ErrorMessage.ShouldBe("Nurodykite oficialaus teksto adresą lrs.lt svetainėje, prasidedantį https://, arba palikite laukelį tuščią.");

        validator.Validate(new ModeratorDescriptionRequest { Description = "Projektas keičia rinkliavas.", Statement = "Bandymas." })
            .IsValid.ShouldBeTrue("the address is optional");
    }

    [Fact]
    public void Writing_the_description_may_change_the_text_or_only_its_address()
    {
        RecordRules.CheckDescriptionWrite("open", "Tekstas.", "Tekstas.", "Bandymas.", "https://lrs.lt/a", "https://lrs.lt/a").ShouldBe("description.unchanged");
        RecordRules.CheckDescriptionWrite("open", "Tekstas.", "Tekstas.", "Bandymas.", null, "https://lrs.lt/a").ShouldBeNull();
        RecordRules.CheckDescriptionWrite("open", "Tekstas.", "Tekstas.", "Bandymas.", "https://lrs.lt/a", null).ShouldBeNull();
        RecordRules.CheckDescriptionWrite("open", "Tekstas.", "Kitas tekstas.", "Bandymas.", "https://lrs.lt/a", "https://lrs.lt/a").ShouldBeNull();
    }
}
