using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Lt2.IntegrationTests.Infrastructure;

/// <summary>
/// A mail server on a loopback port that speaks just enough SMTP for MailKit: it counts the connections it was opened and
/// closed, keeps each message's recipients, and can drop the connection after a given number of messages, as a real server
/// does on an idle timeout or a cap on messages per connection.
/// </summary>
public sealed class FakeSmtpServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly List<string> _recipients = [];
    private readonly Task _accepting;
    private int _opened;
    private int _closed;
    private int _messages;

    public FakeSmtpServer()
    {
        _listener.Start();
        _accepting = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>After this many messages in all (counted from the start), the server closes the connection that took the last one.</summary>
    public int? DropAfter { get; set; }

    public int Opened => Volatile.Read(ref _opened);

    /// <summary>Connections that are over, by the client's QUIT or by the server's drop.</summary>
    public int Closed => Volatile.Read(ref _closed);

    public IReadOnlyList<string> Recipients
    {
        get
        {
            lock (_recipients)
            {
                return [.. _recipients];
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try
        {
            await _accepting;
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
        }

        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            var client = await _listener.AcceptTcpClientAsync(_stop.Token);
            Interlocked.Increment(ref _opened);
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            using (client)
            await using (var stream = client.GetStream())
            {
                using var reader = new StreamReader(stream, Encoding.ASCII);
                await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
                await writer.WriteLineAsync("220 smtp.pavyzdys.test ESMTP");
                var to = new List<string>();
                while (await reader.ReadLineAsync(_stop.Token) is { } line)
                {
                    var verb = line.Length >= 4 ? line[..4].ToUpperInvariant() : line.ToUpperInvariant();
                    switch (verb)
                    {
                        case "EHLO":
                        case "HELO":
                            await writer.WriteLineAsync("250 smtp.pavyzdys.test");
                            break;
                        case "MAIL":
                            to.Clear();
                            await writer.WriteLineAsync("250 OK");
                            break;
                        case "RCPT":
                            to.Add(line[(line.IndexOf('<', StringComparison.Ordinal) + 1)..line.LastIndexOf('>')]);
                            await writer.WriteLineAsync("250 OK");
                            break;
                        case "DATA":
                            await writer.WriteLineAsync("354 Go ahead");
                            while (await reader.ReadLineAsync(_stop.Token) is { } body && body != ".")
                            {
                            }

                            lock (_recipients)
                            {
                                _recipients.AddRange(to);
                            }

                            await writer.WriteLineAsync("250 Queued");
                            if (Interlocked.Increment(ref _messages) == DropAfter)
                            {
                                return; // the connection goes without a word
                            }

                            break;
                        case "QUIT":
                            await writer.WriteLineAsync("221 Bye");
                            return;
                        default:
                            await writer.WriteLineAsync("250 OK");
                            break;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            Interlocked.Increment(ref _closed);
        }
    }
}
