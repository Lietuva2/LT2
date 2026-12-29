using System.Text.Json;
using Lt2.SharedKernel;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace Lt2.Notifications.Templates;

/// <summary>
/// One kind's part of the gathered email (design 8.24): the things of that kind, each the payload of the email it would be
/// alone, written as a heading and a line per thing (or a few such groups, an empty line between them). Registered with <c>AddNotice</c>, with the kind's own email.
/// </summary>
internal interface INoticePart
{
    /// <summary>The outbox kind of the email the thing is alone.</summary>
    string Kind { get; }

    /// <summary>The part's place in the email: the switches' order.</summary>
    int Order { get; }

    string Render(IReadOnlyList<JsonElement> payloads);

    /// <summary>The subject the thing's own email would have.</summary>
    string SubjectOf(JsonElement payload);
}

/// <summary>The one <see cref="INoticePart"/>: reads each payload as <typeparamref name="TModel"/> and hands them to the template.</summary>
internal sealed class NoticePart<TModel>(string kind, int order, Func<TModel, EmailMessage> alone, Func<IReadOnlyList<TModel>, string> part) : INoticePart
    where TModel : class
{
    public string Kind => kind;

    public int Order => order;

    public string Render(IReadOnlyList<JsonElement> payloads) => part(payloads.Select(Read).ToList());

    public string SubjectOf(JsonElement payload) => alone(Read(payload)).Subject;

    private TModel Read(JsonElement payload) =>
        payload.Deserialize<TModel>(JsonSerializerOptions.Web) ?? throw new InvalidOperationException($"Empty payload of kind '{kind}'.");
}

/// <summary>
/// The gathered email (design 8.24): what one run, one morning or one week holds for a member, a part per kind in the switches'
/// order, each line with its day and its link; its footer links to the choice of how often and to the stop page, as every email
/// of the rhythm (design 8.24.1, <see cref="EmailLayout.BuildNotice"/>). It holds only what the
/// single emails would, and last how many arguments are new on followed bills (design 8.24.2): nothing about the person's side, a
/// bill's participants or other people. One thing alone comes here only with such counts, and keeps its own email's subject. No tracking; full addresses from
/// <c>Site:Address</c>.
/// </summary>
internal sealed class GatheredTemplates(IStringLocalizer<EmailTemplates> l, IOptions<SiteOptions> site, IEnumerable<INoticePart> parts)
{
    private readonly Dictionary<string, INoticePart> _parts = parts.ToDictionary(p => p.Kind, StringComparer.Ordinal);

    public EmailMessage Render(GatheredNoticesEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var rhythm = model.Rhythm is "daily" or "weekly" ? model.Rhythm : "immediate";
        var paragraphs = new List<string> { l[EmailText.Greeting], l["Gathered.Intro." + rhythm] };
        foreach (var group in model.Notices.GroupBy(n => n.Kind, StringComparer.Ordinal)
                     .Select(g => (Part: _parts.GetValueOrDefault(g.Key) ?? throw new InvalidOperationException($"No part for '{g.Key}' in a gathered email."), Items: g.Select(n => n.Payload).ToList()))
                     .OrderBy(g => g.Part.Order))
        {
            // A part may hold more than one paragraph (the planned part's two headings), separated by an empty line.
            paragraphs.AddRange(group.Part.Render(group.Items).Split("\n\n", StringSplitOptions.RemoveEmptyEntries));
        }

        if (model.Arguments is { Bills.Count: > 0 } arguments)
        {
            paragraphs.Add(l["Gathered.Arguments.Title"] + "\n" + string.Join("\n", arguments.Bills.Select(b =>
                l.Format("Gathered.Arguments.Line", $"{b.BillNumber} · {b.BillTitle}", l.Format(LithuanianCounts.Pick(b.Count, "Arguments.New.One", "Arguments.New.Few", "Arguments.New.Many"), b.Count))
                + "\n  " + l.Format("Follow.BillLink", SiteLinks.Absolute(site.Value.Address, b.BillPath)))));
            if (arguments.More)
            {
                paragraphs.Add(l.Format("Gathered.Arguments.More", SiteLinks.Absolute(site.Value.Address, AccountScreens.FollowsList)));
            }
        }

        paragraphs.Add(l[EmailText.Signature]);
        var subject = model.Notices is [var only] ? _parts[only.Kind].SubjectOf(only.Payload) : l["Gathered.Subject." + rhythm].Value;
        return EmailLayout.BuildNotice(
            l, site.Value.Address, model.To, subject, paragraphs, l["Gathered.Reason"], model.AccountPath, model.StopToken);
    }
}
