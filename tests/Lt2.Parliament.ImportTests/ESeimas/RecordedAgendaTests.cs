using System.IO.Compression;
using Lt2.Parliament.Import.Agenda;

namespace Lt2.Parliament.ImportTests.ESeimas;

/// <summary>
/// Design 8.4, "Reading the draft agenda": the parser against two real draft agendas recorded from e-seimas on 2026-12-21
/// (<c>ESeimas/Recorded</c>). Every bill number standing alone in the text is read, each with a stage.
/// </summary>
public sealed class RecordedAgendaTests
{
    internal static string Recorded(string name)
    {
        var path = Path.Combine(Lt2.Tests.Repository.RootPath, "tests", "Lt2.Parliament.ImportTests", "ESeimas", "Recorded", name);
        using var gz = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        using var reader = new StreamReader(gz);
        return reader.ReadToEnd();
    }

    [Fact]
    public void The_2026_12_22_agenda_gives_its_day_and_54_bills_each_with_a_stage()
    {
        var parse = AgendaDocumentParser.Parse(Recorded("agenda-text-2026-12-22.html.gz"));

        parse.Succeeded.ShouldBeTrue();
        parse.Day.ShouldBe(new DateOnly(2026, 12, 22));
        parse.Count.ShouldBe(54);
        var lines = parse.Lines.Split('\n');
        lines[0].ShouldBe("XVP-2135(2) | priėmimas | Akcizų įstatymo Nr. IX-569 78 straipsnio pakeitimo įstatymo projektas");
        lines.Count(l => l.Split(" | ")[1] == "priėmimas").ShouldBe(48);
        lines.Count(l => l.Split(" | ")[1] == "svarstymas").ShouldBe(6);
    }

    [Fact]
    public void The_2026_12_17_agenda_gives_84_bills_and_reads_a_combined_stage()
    {
        var parse = AgendaDocumentParser.Parse(Recorded("agenda-text-2026-12-17.html.gz"));

        parse.Succeeded.ShouldBeTrue();
        parse.Day.ShouldBe(new DateOnly(2026, 12, 17));
        parse.Count.ShouldBe(84);
        var stages = parse.Lines.Split('\n').Select(l => l.Split(" | ")[1]).ToList();
        stages.ShouldNotContain("");
        stages.Count(s => s == "pateikimas, svarstymas, priėmimas").ShouldBe(3);
        stages.Count(s => s == "pateikimas").ShouldBe(15);
    }
}
