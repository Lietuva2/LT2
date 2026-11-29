namespace Lt2.Web.Client.Components;

/// <summary>
/// How the page's shared states (<c>MyBillState</c>, <c>CommentState</c>, <c>MyAgendaState</c>, <see cref="MyAccountState"/>)
/// read the person's own answers for the islands that await them: a read that fails on the network or runs out of time
/// answers null, as a refused one does, so every island awaiting it keeps what it shows instead of failing (the page's error
/// bar); and such an answer is not kept for the page, so the next read asks again.
/// </summary>
public static class SharedRead
{
    /// <summary>
    /// The answer, or null when the request did not reach the server or got no answer in time (an <see cref="HttpClient"/>
    /// timeout is a cancellation). On the server a read stopped with its request ends the render with its own exception,
    /// which passes.
    /// </summary>
    public static async Task<T?> QuietAsync<T>(Func<Task<T?>> read)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(read);
        try
        {
            return await read();
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>Whether a shared read may serve the next island: still going, or answered with a value.</summary>
    public static bool Keeps<T>([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] Task<T?>? task)
        where T : class =>
        task is not null && !task.IsFaulted && !task.IsCanceled && !(task.IsCompletedSuccessfully && task.Result is null);
}
