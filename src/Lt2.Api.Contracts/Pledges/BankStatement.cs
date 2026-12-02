using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Lt2.Api.Contracts.Pledges;

/// <summary>
/// One incoming payment of a bank statement as the administrators' page reads it (design 8.30.1): the bank's own key for the
/// line, its date, the sum in cents and the payment code found in its purpose (null when there is none). Nothing about the
/// payer: their name and account stay in the file, which never leaves the administrator's browser.
/// </summary>
public sealed record BankStatementLine(string Key, string Date, long Cents, string? Reference);

/// <summary>A statement read: its incoming payments in euros, or why it could not be read (<c>pledge.statement</c>).</summary>
public sealed record BankStatementReading(IReadOnlyList<BankStatementLine> Lines, string? Refusal);

/// <summary>
/// Reads a bank account statement exported as CSV (design 8.30.1): SEB's "Išrašas" (semicolons, quoted fields, a title line
/// before the header, UTF-8 with or without a BOM). Only incoming euro payments are kept. A pure function, run in the browser.
/// </summary>
public static class BankStatement
{
    /// <summary>The largest file the page reads, in bytes.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>The most payment lines one import sends.</summary>
    public const int MaxLines = 2000;

    public const string Refused = "pledge.statement";

    public static BankStatementReading Read(string? text)
    {
        var rows = Rows(text ?? "");
        var header = rows.FindIndex(r => Column(r, "SUMA") >= 0 && Column(r, "MOKĖJIMO PASKIRTIS") >= 0);
        if (header < 0)
        {
            return new([], Refused);
        }

        var h = rows[header];
        int doc = Column(h, "DOK NR."), date = Column(h, "DATA"), currency = Column(h, "VALIUTA"), amount = Column(h, "SUMA"),
            purpose = Column(h, "MOKĖJIMO PASKIRTIS"), transaction = Column(h, "TRANSAKCIJOS KODAS"), note = Column(h, "NUORODA"),
            side = Column(h, "DEBETAS/KREDITAS");
        if (date < 0 || side < 0)
        {
            return new([], Refused);
        }

        var lines = new List<BankStatementLine>();
        foreach (var row in rows.Skip(header + 1))
        {
            if (Cell(row, side).ToUpperInvariant() is not ("C" or "K" or "CR" or "KREDITAS" or "CREDIT"))
            {
                continue;
            }

            if (currency >= 0 && Cell(row, currency) is { Length: > 0 } c && !c.Equals("EUR", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (Cents(Cell(row, amount)) is not { } cents || cents <= 0)
            {
                continue;
            }

            var day = Cell(row, date);
            var id = Cell(row, transaction);
            var key = id.Length > 0 ? "t:" + id : $"d:{day}|{Cell(row, doc)}|{cents}|{Cell(row, purpose)}";
            lines.Add(new(Key(key), day, cents, PledgeReferences.Find(Cell(row, purpose)) ?? PledgeReferences.Find(Cell(row, note))));
        }

        return lines.Count > MaxLines ? new([], Refused) : new(lines, null);
    }

    /// <summary>A sum as a statement writes it ("1 234,56", "1234.56", "25"), in cents; null when it is not one.</summary>
    public static long? Cents(string? written)
    {
        var t = new string((written ?? "").Where(ch => !char.IsWhiteSpace(ch) && ch != ' ').ToArray());
        var comma = t.LastIndexOf(',');
        var dot = t.LastIndexOf('.');
        var decimalAt = Math.Max(comma, dot);
        if (decimalAt >= 0 && t.Length - decimalAt - 1 is 1 or 2)
        {
            t = t[..decimalAt].Replace(",", "", StringComparison.Ordinal).Replace(".", "", StringComparison.Ordinal) + "." + t[(decimalAt + 1)..];
        }
        else
        {
            t = t.Replace(",", "", StringComparison.Ordinal).Replace(".", "", StringComparison.Ordinal);
        }

        return decimal.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d)
            && Math.Abs(d) < 1_000_000_000m
            ? (long)Math.Round(d * 100, MidpointRounding.AwayFromZero)
            : null;
    }

    /// <summary>Whole euros counted for a sum in cents: rounded half up (25,50 € counts as 26 €).</summary>
    public static int Euros(long cents) => (int)Math.Min(int.MaxValue, (cents + 50) / 100);

    /// <summary>The line's key as the server keeps it: a hash, so no bank identifier is stored as it was written.</summary>
    private static string Key(string raw) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));

    private static int Column(List<string> header, string name) =>
        header.FindIndex(c => c.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));

    private static string Cell(List<string> row, int i) => i >= 0 && i < row.Count ? row[i].Trim() : "";

    /// <summary>The rows of a semicolon-separated file: quoted fields may hold semicolons, doubled quotes and line breaks.</summary>
    private static List<List<string>> Rows(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        var start = text.Length > 0 && text[0] == '﻿' ? 1 : 0;
        for (var i = start; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (ch == '"')
                {
                    quoted = false;
                }
                else
                {
                    cell.Append(ch);
                }
            }
            else if (ch == '"')
            {
                quoted = true;
            }
            else if (ch == ';')
            {
                row.Add(cell.ToString());
                cell.Clear();
            }
            else if (ch is '\r' or '\n')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                row.Add(cell.ToString());
                cell.Clear();
                rows.Add(row);
                row = [];
            }
            else
            {
                cell.Append(ch);
            }
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            rows.Add(row);
        }

        return rows;
    }
}
