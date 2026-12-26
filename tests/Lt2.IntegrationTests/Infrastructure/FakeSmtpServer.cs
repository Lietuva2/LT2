using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Lt2.IntegrationTests.Infrastructure;

/// <summary>
/// A mail server on a loopback port that speaks just enough SMTP for MailKit: it counts the connections it was opened and
/// closed and had open at once, keeps each message's sender and recipients, can refuse a connection beyond a limit, and can drop the connection after a given number of messages, as a real server
/// does on an idle timeout or a cap on messages per connection.
/// </summary>
public sealed class FakeSmtpServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly List<(string From, string To)> _envelopes = [];
    private readonly Lock _sessions = new();
    private readonly Task _accepting;
    private int _opened;
    private int _closed;
    private int _messages;
    private int _open;
    private int _mostOpen;
    private int _refused;

    public FakeSmtpServer()
    {
        _listener.Start();
        _accepting = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>After this many messages in all (counted from the start), the server closes the connection that took the last one.</summary>
    public int? DropAfter { get; set; }

    /// <summary>How many connections may be open at once, as a provider limits an account; one more is refused with a 421.</summary>
    public int? MaxSessions { get; set; }

    /// <summary>The most connections open at once.</summary>
    public int MostOpen => Volatile.Read(ref _mostOpen);

    /// <summary>Connections refused for <see cref="MaxSessions"/>.</summary>
    public int Refused => Volatile.Read(ref _refused);

    public int Opened => Volatile.Read(ref _opened);

    /// <summary>Connections that are over, by the client's QUIT or by the server's drop.</summary>
    public int Closed => Volatile.Read(ref _closed);

    public IReadOnlyList<string> Recipients => [.. Envelopes.Select(e => e.To)];

    /// <summary>Each message's sender address and recipient, in the order taken.</summary>
    public IReadOnlyList<(string From, string To)> Envelopes
    {
        get
        {
            lock (_envelopes)
            {
                return [.. _envelopes];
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
        bool admitted;
        lock (_sessions)
        {
            _open++;
            _mostOpen = Math.Max(_mostOpen, _open);
            admitted = MaxSessions is not { } most || _open <= most;
        }

        try
        {
            using (client)
            await using (var stream = client.GetStream())
            {
                using var reader = new StreamReader(stream, Encoding.ASCII);
                await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
                if (!admitted)
                {
                    Interlocked.Increment(ref _refused);
                    await writer.WriteLineAsync("421 Too many connections");
                    return;
                }

                await writer.WriteLineAsync("220 smtp.pavyzdys.test ESMTP");
                var from = "";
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
                            from = Address(line);
                            await writer.WriteLineAsync("250 OK");
                            break;
                        case "RCPT":
                            to.Add(Address(line));
                            await writer.WriteLineAsync("250 OK");
                            break;
                        case "DATA":
                            await writer.WriteLineAsync("354 Go ahead");
                            while (await reader.ReadLineAsync(_stop.Token) is { } body && body != ".")
                            {
                            }

                            lock (_envelopes)
                            {
                                _envelopes.AddRange(to.Select(t => (from, t)));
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
            lock (_sessions)
            {
                _open--;
            }

            Interlocked.Increment(ref _closed);
        }
    }

    private static string Address(string line)
    {
        var start = line.IndexOf('<', StringComparison.Ordinal) + 1;
        return line[start..line.IndexOf('>', start)];
    }
}
