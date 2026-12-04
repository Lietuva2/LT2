using Lt2.Api.Contracts.Parliament;
using Lt2.Parliament;

namespace Lt2.Web.Services;

/// <summary>Hand-written mapping of the committees' work (design 8.32) to the API contracts.</summary>
internal static class CommitteeMapping
{
    public static CommitteePlanResponse? Map(CommitteePlan? p) =>
        p is null ? null : new(CommitteeEntryWrites.Ref(p.Committee), p.Day, p.StartsAt, p.SourceUrl);

    public static CommitteeSittingResponse? Map(CommitteeSittingInfo? s) =>
        s is null ? null : new(s.StartsAt, s.EndsAt, s.Room, s.Closed, s.Remote, s.Extraordinary);

    public static CommitteeDayResponse Map(CommitteeDay d) =>
        new(CommitteeEntryWrites.Ref(d.Committee), d.Day, Map(d.Sitting), d.SourceUrl, d.Bills.Select(b => new CommitteeDayBillResponse(b.Number, b.Title, b.Stage)).ToList());

    public static BillCommitteeResponse? Map(BillCommitteeInfo? b) =>
        b is null || (b.Lead is null && b.Next is null && b.Conclusion is null)
            ? null
            : new(b.Lead is null ? null : CommitteeEntryWrites.Ref(b.Lead), Map(b.Next), b.Conclusion is null ? null : CommitteeEntryWrites.Map(b.Conclusion));
}
