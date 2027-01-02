using SkiaSharp;

namespace Lt2.Web.Previews;

/// <summary>What a list's picture says, line by line; the title alone is always there.</summary>
internal sealed record ListCard(string? Label, string Title, string? Detail, string? Call)
{
    /// <summary>
    /// The first thing chosen is the title, under the list's name, and the rest stand under it; the name is the title when nothing is
    /// chosen.
    /// </summary>
    public static ListCard Of(ListPreview list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return list.Chosen.Count == 0
            ? new ListCard(null, list.Name, null, list.Call)
            : new ListCard(list.Name, char.ToUpperInvariant(list.Chosen[0][0]) + list.Chosen[0][1..],
                list.Chosen.Count == 1 ? null : string.Join(" · ", list.Chosen.Skip(1)), list.Call);
    }
}

/// <summary>
/// Draws a shared list's link-preview image (design 8.22.5; owner, 2027-01-02) as a bill's is (<see cref="BillPreviewImage"/>), on the
/// shared ground and mark: the list's name, what is chosen in it, a short title larger, and the line that invites the reader.
/// </summary>
internal static class ListPreviewImage
{
    /// <summary>The title's size on one line at most; a title that does not fit one line at the bills' size takes up to three.</summary>
    public const float LargestTitle = 150;

    public static byte[] Draw(ListCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return PreviewDrawing.Draw((canvas, top, bottom) => DrawBody(canvas, card, top, bottom));
    }

    private static void DrawBody(SKCanvas canvas, ListCard card, float top, float bottom)
    {
        const float width = PreviewDrawing.ContentWidth;
        using var labelFont = new SKFont(PreviewDrawing.Text, 38);
        using var titleFont = new SKFont(PreviewDrawing.Display, PreviewDrawing.SizeToFit(card.Title, PreviewDrawing.Display, width, LargestTitle, BillPreviewImage.TitleSize));
        using var detailFont = new SKFont(PreviewDrawing.Text, 34);
        using var callFont = new SKFont(PreviewDrawing.Bold, 34);
        using var ink = new SKPaint { IsAntialias = true, Color = PreviewDrawing.Ink };
        using var ink2 = new SKPaint { IsAntialias = true, Color = PreviewDrawing.Ink2 };
        using var brand = new SKPaint { IsAntialias = true, Color = PreviewDrawing.Brand };

        // Each part: its lines, their font and colour, the height of a line and the space before the part.
        var parts = new List<(IReadOnlyList<string> Lines, SKFont Font, SKPaint Paint, float Line, float Before)>();
        void Add(string? text, SKFont font, SKPaint paint, int max, float line, float before)
        {
            if (text is not null)
            {
                parts.Add((PreviewDrawing.Balanced(text, font, width, max), font, paint, line, parts.Count == 0 ? 0 : before));
            }
        }

        Add(card.Label, labelFont, ink2, 2, 46, 0);
        Add(card.Title, titleFont, ink, 3, titleFont.Size * 1.03f, 12);
        Add(card.Detail, detailFont, ink2, 3, 42, 14);
        Add(card.Call, callFont, brand, 2, 42, 26);

        var y = top + Math.Max(0, (bottom - top - parts.Sum(p => p.Before + p.Lines.Count * p.Line)) / 2);
        foreach (var (lines, font, paint, line, before) in parts)
        {
            y += before;
            foreach (var text in lines)
            {
                canvas.DrawText(text, PreviewDrawing.Centre, y + line * 0.8f, SKTextAlign.Center, font, paint);
                y += line;
            }
        }
    }
}
