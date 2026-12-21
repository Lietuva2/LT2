namespace Lt2.Parliament.Domain;

/// <summary>Why the server does not save a day it read from its draft agenda document (<see cref="AgendaDocumentRules"/>).</summary>
internal static class AgendaDocumentHolds
{
    /// <summary>A line the entry refuses: nothing of the day is saved.</summary>
    public const string RefusedLines = ReadingProblems.RefusedLines;

    /// <summary>The entry reads fewer bills than the document lists.</summary>
    public const string CountDiffers = ReadingProblems.CountDiffers;

    /// <summary>More than a third of the day's earlier bills would leave it: usually a misread document, not a changed agenda.</summary>
    public const string TooManyRemoved = ReadingProblems.TooManyRemoved;
}

/// <summary>
/// Design 8.4, "Reading the draft agenda": the checks a day read from its document passes before the server saves it, the
/// same the browser skill makes on the preview. Pure.
/// </summary>
internal static class AgendaDocumentRules
{
    /// <summary>
    /// Null when the day may be saved: no refused line, as many bills as the document listed, and no more than a third of the
    /// day's earlier bills taken off it (any number when the day had none). Otherwise the hold
    /// (<see cref="AgendaDocumentHolds"/>).
    /// </summary>
    /// <param name="documentCount">The bills the document listed.</param>
    /// <param name="refused">The lines the preview refused.</param>
    /// <param name="bills">The bills the preview read.</param>
    /// <param name="kept">Of those, the ones already on the day (unchanged or with another stage).</param>
    /// <param name="removed">The day's bills the save would take off it.</param>
    public static string? Hold(int documentCount, int refused, int bills, int kept, int removed)
    {
        if (refused > 0)
        {
            return AgendaDocumentHolds.RefusedLines;
        }

        if (bills != documentCount)
        {
            return AgendaDocumentHolds.CountDiffers;
        }

        var earlier = kept + removed;
        return earlier > 0 && removed * 3 > earlier ? AgendaDocumentHolds.TooManyRemoved : null;
    }
}
