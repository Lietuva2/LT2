using FluentValidation;
using Microsoft.Extensions.Localization;

namespace Lt2.Api.Contracts.Me;

/// <summary><c>POST /api/v1/me/news/seen</c> (design 8.35.4): the codes of the news that stood on the caller's screen, as their own page has them.</summary>
public sealed record NewsSeenRequest
{
    /// <summary>At most this many codes in one request; the page sends them in parts.</summary>
    public const int MaxCodes = 100;

    public IReadOnlyList<Guid> Codes { get; init; } = [];
}

public sealed class NewsSeenRequestValidator : AbstractValidator<NewsSeenRequest>
{
    public NewsSeenRequestValidator(IStringLocalizer<ValidationMessages> l)
    {
        ArgumentNullException.ThrowIfNull(l);
        RuleFor(x => x.Codes).Must(c => c is { Count: > 0 and <= NewsSeenRequest.MaxCodes }).WithMessage(l["NewsSeen.Count"]);
    }
}

/// <summary>What the caller has seen of their own news (design 8.35.4); in the browser, plain HTTP.</summary>
public interface IMyNewsApi
{
    /// <summary>Sent while the page is read, only from the browser.</summary>
    Task<ApiResult> SeenAsync(NewsSeenRequest request, CancellationToken cancellationToken = default) => throw BrowserOnly.Write<IMyNewsApi>();
}
