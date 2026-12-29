using System.Globalization;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;

namespace Lt2.Web.Client.Api;

/// <summary>The browser's <see cref="IProposalsApi"/> (design 8.33).</summary>
internal sealed class HttpProposalsApi(ApiHttp http) : IProposalsApi
{
    public Task<ApiResult<ProposalBillsResponse>> GetProposalsAsync(
        string? query = null, string? sort = null, bool broadInterest = false, int? limit = null, string? cursor = null, string? committee = null, bool mine = false,
        CancellationToken cancellationToken = default) =>
        http.SendAsync<ProposalBillsResponse>(
            HttpMethod.Get,
            ParliamentRoutes.Proposals + HttpParliamentApi.Query(
                ("q", query), ("sort", sort), ("broadInterest", broadInterest ? "true" : null), ("limit", limit?.ToString(CultureInfo.InvariantCulture)), ("cursor", cursor),
                ("committee", committee), ("mine", mine ? "true" : null)),
            null, cancellationToken);

    public Task<ApiResult<MyProposalsResponse>> GetMineAsync(CancellationToken cancellationToken = default) =>
        http.SendAsync<MyProposalsResponse>(HttpMethod.Get, ParliamentRoutes.MyProposals, null, cancellationToken);

    public Task<ApiResult<ProposalSupportResponse>> SupportAsync(string billNumber, Guid id, CancellationToken cancellationToken = default) =>
        http.SendAsync<ProposalSupportResponse>(HttpMethod.Put, ParliamentRoutes.ProposalSupportOf(billNumber, id), null, cancellationToken);

    public Task<ApiResult<ProposalSupportResponse>> WithdrawAsync(string billNumber, Guid id, CancellationToken cancellationToken = default) =>
        http.SendAsync<ProposalSupportResponse>(HttpMethod.Delete, ParliamentRoutes.ProposalSupportOf(billNumber, id), null, cancellationToken);

    public Task<ApiResult> DescribeAsync(Guid id, ProposalDescriptionRequest request, CancellationToken cancellationToken = default) =>
        http.SendAsync(HttpMethod.Put, ParliamentRoutes.ProposalDescriptionOf(id), request, cancellationToken);

    public Task<ApiResult> RemoveDescriptionAsync(Guid id, CancellationToken cancellationToken = default) =>
        http.SendAsync(HttpMethod.Delete, ParliamentRoutes.ProposalDescriptionOf(id), null, cancellationToken);

    public Task<ApiResult> DescribeByAiAsync(Guid id, CancellationToken cancellationToken = default) =>
        http.SendAsync(HttpMethod.Post, ParliamentRoutes.ProposalAiDescriptionOf(id), null, cancellationToken);

    public Task<ApiResult<BillConclusionsResponse>> LookUpConclusionsAsync(string billNumber, CancellationToken cancellationToken = default) =>
        http.SendAsync<BillConclusionsResponse>(HttpMethod.Post, ParliamentRoutes.BillConclusionsOf(billNumber), null, cancellationToken);
}
