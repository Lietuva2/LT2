using System.Text.RegularExpressions;
using MailKit.Net.Smtp;

namespace Lt2.Notifications.Transports;

/// <summary>What a failed send says about who is to blame (design 8.19.6).</summary>
internal enum SendFailure
{
    /// <summary>Anything else: a temporary answer about the recipient, a refused message, a message that cannot be rendered. Retried with backoff.</summary>
    Other,

    /// <summary>
    /// The receiving server refused the recipient's mailbox for good (5.1.x but 5.1.7 and 5.1.8, 5.2.x, or a plain 5xx to RCPT TO).
    /// The only failure that can put a recipient on the suppression list, and only while the run of such refusals is short
    /// (<see cref="SmtpRefusals.IsDeadMailbox"/>).
    /// </summary>
    Mailbox,

    /// <summary>
    /// The sender or the account is refused: a reply to MAIL FROM or to the authentication, an enhanced status 4.7.x or 5.7.x, a
    /// 5.1.7 or 5.1.8 (the sender's address), or a reply that speaks of a limit, a quota or a rate. Says nothing about the recipient: the message waits and the stream
    /// pauses.
    /// </summary>
    Sender,

    /// <summary>
    /// The mail server could not be reached or talked to: the connection or its TLS failed, timed out or broke, or the server
    /// said it is not available (421 with nothing about the sender). Says nothing about this message or its recipient: the
    /// message waits untried and the stream pauses for a short while.
    /// </summary>
    Unreachable,
}

/// <summary>Reads a failed SMTP send: a pure function of the exception, so the rule is testable over real reply lines.</summary>
internal static partial class SmtpRefusals
{
    /// <summary>How long a stream stops sending after the server refused its sender or account.</summary>
    internal static readonly TimeSpan StreamPause = TimeSpan.FromHours(1);

    /// <summary>
    /// How long a stream stops sending after its mail server could not be reached: short, so a passing fault delays codes little,
    /// and long enough that an outage costs one try every few minutes instead of an attempt of every waiting message.
    /// </summary>
    internal static readonly TimeSpan UnreachablePause = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How many mailbox refusals in a row on a stream (design 8.19.6, owner 2026-12-14) are taken as dead mailboxes. At the
    /// fifth, with no send between, the cause is more likely ours (the provider, our sender's standing) than five dead mailboxes:
    /// the message is retried, nobody is suppressed, and the MPs' stream pauses for <see cref="StreamPause"/>, until a send succeeds.
    /// </summary>
    internal const int MailboxRunLimit = 5;

    /// <summary>
    /// Whether a mailbox refusal is taken as a dead mailbox, given how many mailbox refusals in a row the stream has had with this
    /// one counted (reset by any successful send): the first four are, the fifth and later are not (design 8.19.6). A message to
    /// a dead mailbox is not tried again, and an MP's address goes on the suppression list.
    /// </summary>
    public static bool IsDeadMailbox(int refusalsInRow) => refusalsInRow < MailboxRunLimit;

    public static SendFailure Classify(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (error is MailKit.Security.AuthenticationException)
        {
            return SendFailure.Sender;
        }

        if (error is not SmtpCommandException smtp)
        {
            return Unreachable(error) ? SendFailure.Unreachable : SendFailure.Other;
        }

        var text = smtp.Message ?? "";
        var status = (int)smtp.StatusCode;
        var enhanced = EnhancedStatus().Match(text);
        var cls = enhanced.Success ? enhanced.Groups[1].Value : "";
        var subject = enhanced.Success ? enhanced.Groups[2].Value : "";
        var detail = enhanced.Success ? enhanced.Groups[3].Value : "";

        // 421: the server is closing the connection or not taking mail now, whatever command it answered; unless it speaks of a
        // policy (4.7.x) or a limit, which are the sender's, below.
        if (smtp.StatusCode == SmtpStatusCode.ServiceNotAvailable && subject != "7" && !LimitText().IsMatch(text))
        {
            return SendFailure.Unreachable;
        }

        // A message too big is about the message, not the sender's quota.
        if ((cls is "4" or "5" && subject == "3") || SizeText().IsMatch(text))
        {
            return SendFailure.Other;
        }

        // 5.1.7 (a bad sender's mailbox address syntax) and 5.1.8 (a bad sender's system address) are about our sender, whichever
        // command they answer.
        if (smtp.ErrorCode == SmtpErrorCode.SenderNotAccepted || (cls == "5" && subject == "1" && detail is "7" or "8"))
        {
            return SendFailure.Sender;
        }

        // Any other 5.1.x (the address) and 5.2.x (the mailbox, even "over quota") belong to the recipient, whatever else the line says.
        var mailboxCode = cls == "5" && subject is "1" or "2";
        if (smtp.ErrorCode == SmtpErrorCode.RecipientNotAccepted && status is >= 500 and < 600 && mailboxCode)
        {
            return SendFailure.Mailbox;
        }

        var policy = enhanced.Success && subject == "7" && cls is "4" or "5" && !Greylisting().IsMatch(text);
        if (policy || LimitText().IsMatch(text))
        {
            return SendFailure.Sender;
        }

        return smtp.ErrorCode == SmtpErrorCode.RecipientNotAccepted && status is >= 500 and < 600 ? SendFailure.Mailbox : SendFailure.Other;
    }

    /// <summary>
    /// A failure to reach or talk to the mail server rather than an answer about a message: the socket, TLS, a timeout, a
    /// connection that broke or was never made, or a reply the client could not read.
    /// </summary>
    private static bool Unreachable(Exception error) =>
        error is System.Net.Sockets.SocketException
            or IOException
            or TimeoutException
            or MailKit.Security.SslHandshakeException
            or MailKit.ServiceNotConnectedException
            or MailKit.ProtocolException;

    [GeneratedRegex(@"(?<![\d.])([245])\.(\d{1,3})\.(\d{1,3})(?![\d.])")]
    private static partial Regex EnhancedStatus();

    [GeneratedRegex(@"\b(rate|quota|limit|limits|limited|too many|throttl\w*)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LimitText();

    [GeneratedRegex(@"gr[ae]y-?list", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Greylisting();

    [GeneratedRegex(@"message size|size limit|too large|too big", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SizeText();
}
