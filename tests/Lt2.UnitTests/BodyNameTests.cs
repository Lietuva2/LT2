using Lt2.Parliament.Import;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.UnitTests;

/// <summary>
/// A body's name is the one its latest membership carries, whichever MP lists it last (design 8.32.1: the committees' events
/// and agendas name a committee as it is called now).
/// </summary>
public sealed class BodyNameTests
{
    [Fact]
    public void A_renamed_committee_takes_the_name_of_its_latest_membership_whatever_the_order()
    {
        var old = new ParsedMembership(101, "Ekonomikos komitetas", BodyKind.Committee, "narys", new DateOnly(2024, 11, 14), new DateOnly(2025, 1, 20));
        var renamed = new ParsedMembership(101, "Ekonomikos ir inovacijų komitetas", BodyKind.Committee, "narys", new DateOnly(2025, 1, 21), null);
        var other = new ParsedMembership(102, "Biudžeto ir finansų komitetas", BodyKind.Committee, "narys", new DateOnly(2024, 11, 14), null);

        ParliamentImporter.CurrentBodyNames([renamed, old, other])[101].ShouldBe("Ekonomikos ir inovacijų komitetas");
        ParliamentImporter.CurrentBodyNames([old, renamed, other])[101].ShouldBe("Ekonomikos ir inovacijų komitetas");
        ParliamentImporter.CurrentBodyNames([old, other])[102].ShouldBe("Biudžeto ir finansų komitetas");
    }

    [Fact]
    public void On_the_same_start_an_open_membership_names_the_body()
    {
        var ended = new ParsedMembership(101, "Ekonomikos komitetas", BodyKind.Committee, "narys", new DateOnly(2025, 1, 21), new DateOnly(2025, 3, 1));
        var open = new ParsedMembership(101, "Ekonomikos ir inovacijų komitetas", BodyKind.Committee, "pirmininkas", new DateOnly(2025, 1, 21), null);

        ParliamentImporter.CurrentBodyNames([open, ended])[101].ShouldBe("Ekonomikos ir inovacijų komitetas");
        ParliamentImporter.CurrentBodyNames([ended, open])[101].ShouldBe("Ekonomikos ir inovacijų komitetas");
    }
}
