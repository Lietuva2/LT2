using System.Security.Cryptography;
using System.Text;
using Lt2.Parliament.Import.Client;

namespace Lt2.UnitTests;

/// <summary>Design 7.2: an answer that differs from the last only in the second the open data made it is the same answer.</summary>
public sealed class SeimasAnswersTests
{
    private static byte[] Answer(string stamp, string data = "<SeimoKadencija kadencijos_id=\"10\"/>") => Encoding.UTF8.GetBytes(
        $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<SeimoInformacija pavadinimas=\"Seimo kadencijos\" suformavimo_laikas=\"{stamp}\" šaltinis=\"www.lrs.lt\">{data}</SeimoInformacija>");

    [Fact]
    public void Answers_made_at_different_seconds_with_the_same_data_have_one_fingerprint() =>
        SeimasAnswers.Fingerprint(Answer("2026-12-03 22:02:55")).ShouldBe(SeimasAnswers.Fingerprint(Answer("2026-12-03 22:17:56")));

    [Fact]
    public void Answers_with_different_data_have_different_fingerprints() =>
        SeimasAnswers.Fingerprint(Answer("2026-12-03 22:02:55")).ShouldNotBe(
            SeimasAnswers.Fingerprint(Answer("2026-12-03 22:02:55", "<SeimoKadencija kadencijos_id=\"11\"/>")));

    [Fact]
    public void An_answer_without_the_stamp_is_fingerprinted_whole()
    {
        var body = Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<posedziai><posedis pos_id=\"-502209\"/></posedziai>");

        SeimasAnswers.Fingerprint(body).ShouldBe(Convert.ToHexStringLower(SHA256.HashData(body)));
    }

    [Fact]
    public void The_stamp_is_looked_for_only_in_the_root_element_so_data_that_quotes_it_still_counts()
    {
        var padding = new string(' ', 2000);
        var body = (string stamp) => Encoding.UTF8.GetBytes($"<SeimoInformacija>{padding}<Tekstas suformavimo_laikas=\"{stamp}\"/></SeimoInformacija>");

        SeimasAnswers.Fingerprint(body("a")).ShouldNotBe(SeimasAnswers.Fingerprint(body("b")));
    }
}
