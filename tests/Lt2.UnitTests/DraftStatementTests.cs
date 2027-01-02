using Lt2.Appeals.Domain;
using Lt2.SharedKernel;

namespace Lt2.UnitTests;

/// <summary>
/// Design 8.13: the public note of an AI description says what was read and what was left out, and never that a document was
/// missing, which the assistant cannot know; what it says was left out is kept.
/// </summary>
public sealed class DraftStatementTests
{
    private static readonly BillDocument Note = new(BillDocumentKinds.ExplanatoryNote, "Raštas.", null);
    private static readonly BillDocument Text = new(BillDocumentKinds.BillText, "Tekstas.", null);
    private static readonly BillDocument Comparison = new(BillDocumentKinds.Comparison, "Lyginamasis.", null);
    private static readonly BillDocument Pasted = new(BillDocumentKinds.Pasted, "Įklijuota.", null);

    [Theory]
    [InlineData("Perskaitytas projekto tekstas. Lyginamojo varianto nebuvo, todėl neatskirta, kurie žodžiai nauji.", "Perskaitytas projekto tekstas.")]
    [InlineData("Aiškinamasis raštas ir lyginamasis variantas nepateikti.", "Perskaityta: aiškinamasis raštas, projekto tekstas.")]
    [InlineData("Perskaitytas projekto tekstas, lyginamojo varianto negauta. Praleista: Vyriausybės argumentai už projektą.",
        "Perskaityta: aiškinamasis raštas, projekto tekstas. Praleista: Vyriausybės argumentai už projektą.")]
    [InlineData("Perskaitytas projekto tekstas (lyginamasis variantas nepateiktas). Praleista kritika.", "Perskaitytas projekto tekstas. Praleista kritika.")]
    [InlineData("Perskaityti abu tekstai. Lyginamojo varianto neturėta, praleista Specialiųjų tyrimų tarnybos kritika.",
        "Perskaityti abu tekstai. Praleista Specialiųjų tyrimų tarnybos kritika.")]
    [InlineData("Perskaityti abu tekstai. Praleista tarnybos kritika, o lyginamojo varianto nebuvo.", "Perskaityti abu tekstai. Praleista tarnybos kritika.")]
    [InlineData("Perskaityti abu tekstai. Praleista:\n- Vyriausybės argumentai\n- lyginamojo varianto nebuvo", "Perskaityti abu tekstai. Praleista:\n- Vyriausybės argumentai")]
    [InlineData("Perskaityti abu tekstai. Praleista:\n- lyginamasis variantas (nepateiktas)", "Perskaityti abu tekstai.")]
    [InlineData("Aprašyta be lyginamojo varianto.", "Perskaityta: aiškinamasis raštas, projekto tekstas.")]
    public void A_claim_about_a_comparison_version_that_was_not_sent_is_not_published(string statement, string published) =>
        DraftStatements.Publishable(statement, [Note, Text]).ShouldBe(published);

    [Fact]
    public void An_earlier_versions_note_is_named_as_such() =>
        DraftStatements.Publishable("Lyginamasis variantas nepateiktas.", [Text, new(BillDocumentKinds.EarlierExplanatoryNote, "Raštas.", null)])
            .ShouldBe("Perskaityta: projekto tekstas, ankstesnės projekto redakcijos aiškinamasis raštas.");

    [Theory]
    [InlineData("Perskaitytas projekto tekstas. Lyginamasis variantas prie projekto nebuvo pateiktas.", "Perskaitytas projekto tekstas.")]
    [InlineData("Nepateiktas lyginamasis variantas. Praleista: teisininkų pastabos.",
        "Perskaityta: aiškinamasis raštas, projekto tekstas, lyginamasis variantas. Praleista: teisininkų pastabos.")]
    [InlineData("Perskaitytas lyginamasis variantas. Aiškinamojo rašto nebuvo.", "Perskaitytas lyginamasis variantas.")]
    public void A_claim_that_a_document_was_missing_is_not_published_when_it_was_sent(string statement, string published) =>
        DraftStatements.Publishable(statement, [Note, Text, Comparison]).ShouldBe(published);

    [Theory]
    [InlineData("Perskaityti aiškinamasis raštas, projekto tekstas ir lyginamasis variantas. Praleista:\n- lyginamojo varianto dalys, kurios nekeičiamos")]
    [InlineData("Perskaitytas lyginamasis variantas. Lyginamajame variante nėra įsigaliojimo datos.")]
    [InlineData("Perskaityti abu tekstai. Aiškinamajame rašte nėra išlaidų; praleista, kad nėra kitų pasiūlymų.")]
    [InlineData("Perskaitytas aiškinamasis raštas (XVP-0412). Praleista:\n- Vyriausybės argumentai už projektą")]
    public void A_note_that_names_what_was_sent_and_left_out_stays_as_written(string statement) =>
        DraftStatements.Publishable(statement, [Note, Text, Comparison]).ShouldBe(statement);

    [Fact]
    public void A_pasted_text_may_be_a_comparison_version()
    {
        const string read = "Perskaitytas lyginamasis variantas. Praleista: priedai.";
        DraftStatements.Publishable(read, [Pasted]).ShouldBe(read);
        DraftStatements.Publishable("Lyginamojo varianto nebuvo.", [Pasted]).ShouldBe("Perskaityta: moderatoriaus pateiktas tekstas.");
    }

    [Fact]
    public void The_note_stays_within_its_limit()
    {
        var left = "Praleista: " + new string('x', StatementRules.MaxLength - 40) + ".";
        var published = DraftStatements.Publishable("Nėra lyginamojo varianto. " + left, [Note, Text, Comparison]);
        published.ShouldBe(left, "what was left out goes before the account of what was read");
        StatementRules.Check(published, required: true).ShouldBeNull();
    }
}
