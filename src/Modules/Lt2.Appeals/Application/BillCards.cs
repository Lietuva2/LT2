using System.Globalization;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Lt2.Appeals.Application;

/// <summary>
/// The search of bills (design 8.12.5) and the copy it reads, <c>appeals.bill_card</c>. The Parliament module owns the bills and
/// no module reads another's tables, so this module keeps a card per bill: refreshed from <see cref="IBillCatalogue"/> after an
/// import that changed something, after an agenda entry and when the worker starts (<see cref="RefreshAsync"/>; the search itself
/// never writes), and holding the readable title as the record's writers write it (<see cref="WriteAsync(AppealsDb, IBillCatalogue, string, string?, CancellationToken)"/>,
/// in the writer's transaction).
/// </summary>
internal sealed class BillCards(IDbContextFactory<AppealsDb> contexts, IBillCatalogue bills) : IBillCards
{
    internal const string UpsertSql = """
        INSERT INTO appeals.bill_card (bill_number, title, plain_title, title_folded, plain_title_folded)
        VALUES (@number, @title, @plain, @titleFolded, @plainFolded)
        ON CONFLICT (bill_number) DO UPDATE SET
            title = excluded.title, plain_title = excluded.plain_title,
            title_folded = excluded.title_folded, plain_title_folded = excluded.plain_title_folded
        """;

    private const string RefreshSql = """
        INSERT INTO appeals.bill_card (bill_number, title, plain_title, title_folded, plain_title_folded)
        SELECT x.number, x.title, x.plain, x.title_folded, x.plain_folded
        FROM unnest(@numbers, @titles, @titlesFolded, @plains, @plainsFolded) AS x(number, title, title_folded, plain, plain_folded)
        ON CONFLICT (bill_number) DO UPDATE SET title = excluded.title, title_folded = excluded.title_folded
        WHERE appeals.bill_card.title IS DISTINCT FROM excluded.title OR appeals.bill_card.title_folded IS DISTINCT FROM excluded.title_folded
        """;

    /// <summary>
    /// The search's SQL for one to <see cref="SearchText.MaxWords"/> words, by count: a clause per word, ANDed, each finding the word
    /// by its stem as typed (<c>@wN</c>), by its stem folded (<c>@fN</c>), as part of the folded text (<c>@pN</c>) or in a tag (<c>@tN</c>, the bills it finds). Each query is a
    /// parameter, so it is made once per search and the planner can read each branch from its GIN index (a bitmap OR per word, a
    /// bitmap AND across them); the words' text only ever travels as parameters.
    /// </summary>
    private static readonly string[] SearchSql = Enumerable.Range(1, SearchText.MaxWords).Select(count =>
        "SELECT c.bill_number AS \"Value\" FROM appeals.bill_card c WHERE " + string.Join(" AND ", Enumerable.Range(0, count).Select(i => string.Create(
            CultureInfo.InvariantCulture,
            $"(c.search_vector @@ plainto_tsquery('lithuanian'::regconfig, @w{i}) OR c.search_vector_folded @@ plainto_tsquery('lithuanian'::regconfig, @f{i}) OR c.search_folded LIKE @p{i} ESCAPE '\\' OR c.bill_number = ANY(@t{i}))")))).ToArray();

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var all = await bills.AllAsync(cancellationToken);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdvisoryLocks.BillCardsAsync(db, cancellationToken);
        if (all.Count > 0)
        {
            // A card made now takes the readable title of the bill's open or closed record, if it has one; a card that exists keeps
            // the title its writer gave it.
            var plains = await db.BillRecords.AsNoTracking().Shown()
                .Where(r => r.PlainTitle != null)
                .Select(r => new { r.BillNumber, r.PlainTitle })
                .ToDictionaryAsync(r => r.BillNumber, r => r.PlainTitle!, StringComparer.Ordinal, cancellationToken);
            var plainOf = all.Select(b => plains.GetValueOrDefault(b.Number)).ToArray();
            await db.Database.ExecuteSqlRawAsync(
                RefreshSql,
                [
                    new NpgsqlParameter("numbers", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = all.Select(b => b.Number).ToArray() },
                    new NpgsqlParameter("titles", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = all.Select(b => b.Title).ToArray() },
                    new NpgsqlParameter("titlesFolded", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = all.Select(b => TitleFolded(b.Number, b.Title)).ToArray() },
                    new NpgsqlParameter("plains", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = plainOf },
                    new NpgsqlParameter("plainsFolded", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = plainOf.Select(p => p is null ? null : SearchText.Fold(p)).ToArray() },
                ],
                cancellationToken);
        }

        // A card of a bill the catalogue no longer holds goes.
        await db.Database.ExecuteSqlRawAsync(
            "DELETE FROM appeals.bill_card WHERE NOT (bill_number = ANY(@numbers))",
            [new NpgsqlParameter("numbers", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = all.Select(b => b.Number).ToArray() }],
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Writes the card of one bill in the caller's transaction, as its readable title is written (design 8.13.1): the official
    /// title from the catalogue and <paramref name="plainTitle"/> (null when there is none). Nothing is written for a number
    /// the catalogue does not hold.
    /// </summary>
    public static async Task WriteAsync(AppealsDb db, IBillCatalogue bills, string billNumber, string? plainTitle, CancellationToken ct)
    {
        var bill = await bills.FindAsync(billNumber, ct);
        if (bill is not null)
        {
            await WriteAsync(db, bill, plainTitle, ct);
        }
    }

    /// <summary>The same with the bill's facts at hand.</summary>
    public static Task<int> WriteAsync(AppealsDb db, BillFacts bill, string? plainTitle, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync(
            UpsertSql,
            [
                new NpgsqlParameter("number", NpgsqlDbType.Text) { Value = bill.Number },
                new NpgsqlParameter("title", NpgsqlDbType.Text) { Value = bill.Title },
                new NpgsqlParameter("plain", NpgsqlDbType.Text) { Value = (object?)plainTitle ?? DBNull.Value },
                new NpgsqlParameter("titleFolded", NpgsqlDbType.Text) { Value = TitleFolded(bill.Number, bill.Title) },
                new NpgsqlParameter("plainFolded", NpgsqlDbType.Text) { Value = plainTitle is null ? DBNull.Value : SearchText.Fold(plainTitle) },
            ],
            ct);

    public async Task<IReadOnlyCollection<string>?> SearchAsync(string? query, CancellationToken cancellationToken)
    {
        // "#šeima" is a tag (design 8.13.5), every other word is looked for in the bills' numbers, titles and tags.
        var all = SearchText.Words(query);
        var tags = all.Where(w => w.Length > 1 && w[0] == '#').ToList();
        if (tags.Count > 0)
        {
            await using var read = await contexts.CreateDbContextAsync(cancellationToken);
            var with = await BillTags.SearchAsync(read, tags, cancellationToken);
            var others = string.Join(' ', all.Except(tags));
            return others.Length == 0 || with.Count == 0 ? with : (await SearchAsync(others, cancellationToken))?.Where(with.Contains).ToList() ?? (IReadOnlyCollection<string>)with;
        }

        var words = all;
        if (words.Count == 0)
        {
            return null;
        }

        // Every word is found by its stem (the text search, as typed or with Lithuanian letters left out on both sides) or as part
        // of the folded text. Nothing is written here: the copy is kept by the import, the agenda entry and the worker's start.
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var tagged = await BillTags.WithWordsAsync(db, words, cancellationToken);
        var parameters = new List<object>(words.Count * 4);
        for (var i = 0; i < words.Count; i++)
        {
            var folded = SearchText.Fold(words[i]);
            parameters.Add(new NpgsqlParameter(string.Create(CultureInfo.InvariantCulture, $"w{i}"), NpgsqlDbType.Text) { Value = words[i] });
            parameters.Add(new NpgsqlParameter(string.Create(CultureInfo.InvariantCulture, $"f{i}"), NpgsqlDbType.Text) { Value = folded });
            parameters.Add(new NpgsqlParameter(string.Create(CultureInfo.InvariantCulture, $"p{i}"), NpgsqlDbType.Text) { Value = LikePattern(folded) });
            parameters.Add(new NpgsqlParameter(string.Create(CultureInfo.InvariantCulture, $"t{i}"), NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = tagged[i] });
        }

        return await db.Database.SqlQueryRaw<string>(SearchSql[words.Count - 1], [.. parameters]).ToListAsync(cancellationToken);
    }

    private static string TitleFolded(string number, string title) => SearchText.Fold(number + " " + title);

    /// <summary>The LIKE pattern of a word anywhere in a text: <c>\</c>, <c>%</c> and <c>_</c> in it mean themselves.</summary>
    internal static string LikePattern(string word) =>
        "%" + word.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
}
