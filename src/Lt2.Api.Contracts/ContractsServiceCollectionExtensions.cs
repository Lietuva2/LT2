using FluentValidation;
using Lt2.Api.Contracts.Admin;
using Lt2.Api.Contracts.Auth;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.Api.Contracts;

public static class ContractsServiceCollectionExtensions
{
    /// <summary>
    /// Registers the shared validators explicitly (no assembly scanning, so trimming in the browser keeps them).
    /// The same validators run in the browser and on the server (design 3).
    /// </summary>
    public static IServiceCollection AddLt2Validators(this IServiceCollection services)
    {
        services.AddScoped<IValidator<RequestCodeRequest>, RequestCodeRequestValidator>();
        services.AddScoped<IValidator<SignInRequest>, SignInRequestValidator>();
        services.AddScoped<IValidator<PasskeyCredentialRequest>, PasskeyCredentialRequestValidator>();
        services.AddScoped<IValidator<Me.CompleteRegistrationRequest>, Me.CompleteRegistrationRequestValidator>();
        services.AddScoped<IValidator<Me.MyBillsQuery>, Me.MyBillsQueryValidator>();
        services.AddScoped<IValidator<Me.NewsSeenRequest>, Me.NewsSeenRequestValidator>();
        services.AddScoped<IValidator<Me.RoleActivationRequest>, Me.RoleActivationRequestValidator>();
        services.AddScoped<IValidator<GrantRoleRequest>, GrantRoleRequestValidator>();
        services.AddScoped<IValidator<ResetAccountRequest>, ResetAccountRequestValidator>();
        services.AddScoped<IValidator<AccountLockRequest>, AccountLockRequestValidator>();
        services.AddScoped<IValidator<ConfirmIdentityRequest>, ConfirmIdentityRequestValidator>();
        services.AddScoped<IValidator<PasskeyCodeRequest>, PasskeyCodeRequestValidator>();
        services.AddScoped<IValidator<RemoveIdentityRequest>, RemoveIdentityRequestValidator>();
        services.AddScoped<IValidator<AuthorLockRequest>, AuthorLockRequestValidator>();
        services.AddScoped<IValidator<UpdateSettingRequest>, UpdateSettingRequestValidator>();
        services.AddScoped<IValidator<Me.PositionConsentRequest>, Me.PositionConsentRequestValidator>();
        services.AddScoped<IValidator<Me.TermsAcceptanceRequest>, Me.TermsAcceptanceRequestValidator>();
        services.AddScoped<IValidator<Me.InvitationFindRequest>, Me.InvitationFindRequestValidator>();
        services.AddScoped<IValidator<Me.EmailChangeRequest>, Me.EmailChangeRequestValidator>();
        services.AddScoped<IValidator<Me.EmailConfirmRequest>, Me.EmailConfirmRequestValidator>();
        services.AddScoped<IValidator<Me.EmailRestoreRequest>, Me.EmailRestoreRequestValidator>();
        services.AddScoped<IValidator<Me.IdentityCompleteRequest>, Me.IdentityCompleteRequestValidator>();
        services.AddScoped<IValidator<Me.IdentityStartRequest>, Me.IdentityStartRequestValidator>();
        services.AddScoped<IValidator<Me.IdentityPasskeyCodeRequest>, Me.IdentityPasskeyCodeRequestValidator>();
        services.AddScoped<IValidator<Me.ProfileRequest>, Me.ProfileRequestValidator>();
        services.AddScoped<IValidator<Me.ProfileConsentRequest>, Me.ProfileConsentRequestValidator>();
        services.AddScoped<IValidator<Me.MemberReportRequest>, Me.MemberReportRequestValidator>();
        services.AddScoped<IValidator<Appeals.PositionRequest>, Appeals.PositionRequestValidator>();
        services.AddScoped<IValidator<Appeals.ReasonRequest>, Appeals.ReasonRequestValidator>();
        services.AddScoped<IValidator<Appeals.ReportRequest>, Appeals.ReportRequestValidator>();
        services.AddScoped<IValidator<Appeals.ModerationRequest>, Appeals.ModerationRequestValidator>();
        services.AddScoped<IValidator<Appeals.StatementRequest>, Appeals.StatementRequestValidator>();
        services.AddScoped<IValidator<Appeals.DescriptionCheckRequest>, Appeals.DescriptionCheckRequestValidator>();
        services.AddScoped<IValidator<Appeals.BroadInterestRequest>, Appeals.BroadInterestRequestValidator>();

        // The same request when its statement is emailed to the author (design 8.3): the endpoints of those actions ask for it by type.
        services.AddScoped<Appeals.StatementToAuthorRequestValidator>();
        services.AddScoped<IValidator<Appeals.RestrictionRequest>, Appeals.RestrictionRequestValidator>();
        services.AddScoped<IValidator<Feedback.FeedbackRequest>, Feedback.FeedbackRequestValidator>();
        services.AddScoped<IValidator<Feedback.FeedbackReplyRequest>, Feedback.FeedbackReplyRequestValidator>();
        services.AddScoped<IValidator<Pledges.PledgeRequest>, Pledges.PledgeRequestValidator>();
        services.AddScoped<IValidator<Pledges.PledgeWithdrawRequest>, Pledges.PledgeWithdrawRequestValidator>();
        services.AddScoped<IValidator<Pledges.PledgeConfirmRequest>, Pledges.PledgeConfirmRequestValidator>();
        services.AddScoped<IValidator<Pledges.PledgeCampaignRequest>, Pledges.PledgeCampaignRequestValidator>();
        services.AddScoped<IValidator<Pledges.PledgeCloseRequest>, Pledges.PledgeCloseRequestValidator>();
        services.AddScoped<IValidator<Pledges.PledgeReceivedRequest>, Pledges.PledgeReceivedRequestValidator>();
        services.AddScoped<IValidator<Pledges.PledgePayRequest>, Pledges.PledgePayRequestValidator>();
        services.AddScoped<IValidator<Appeals.ModeratorThresholdRequest>, Appeals.ModeratorThresholdRequestValidator>();
        services.AddScoped<IValidator<Appeals.ModeratorDescriptionRequest>, Appeals.ModeratorDescriptionRequestValidator>();
        services.AddScoped<IValidator<Appeals.CloseRecordRequest>, Appeals.CloseRecordRequestValidator>();
        services.AddScoped<IValidator<Appeals.MergeReasonRequest>, Appeals.MergeReasonRequestValidator>();
        services.AddScoped<IValidator<Appeals.FlagRequest>, Appeals.FlagRequestValidator>();
        services.AddScoped<IValidator<Appeals.ModeratorPlannedRequest>, Appeals.ModeratorPlannedRequestValidator>();
        services.AddScoped<IValidator<Parliament.VoteClassificationRequest>, Parliament.VoteClassificationRequestValidator>();
        services.AddScoped<IValidator<Parliament.VoteClassificationResetRequest>, Parliament.VoteClassificationResetRequestValidator>();
        services.AddScoped<IValidator<Parliament.DebateSaveRequest>, Parliament.DebateSaveRequestValidator>();
        services.AddScoped<IValidator<Parliament.ProposalDescriptionRequest>, Parliament.ProposalDescriptionRequestValidator>();
        services.AddScoped<IValidator<Parliament.AgendaEntryRequest>, Parliament.AgendaEntryRequestValidator>();
        services.AddScoped<IValidator<Parliament.AgendaEntryPreviewRequest>, Parliament.AgendaEntryPreviewRequestValidator>();
        services.AddScoped<IValidator<Parliament.CommitteeEntryRequest>, Parliament.CommitteeEntryRequestValidator>();
        services.AddScoped<IValidator<Parliament.CommitteeEntryPreviewRequest>, Parliament.CommitteeEntryPreviewRequestValidator>();
        services.AddScoped<IValidator<Parliament.CommitteeConclusionRequest>, Parliament.CommitteeConclusionRequestValidator>();
        services.AddScoped<IValidator<Digests.UrgentDigestRequest>, Appeals.UrgentDigestRequestValidator>();
        services.AddScoped<IValidator<Appeals.DescriptionDraftRequest>, Appeals.DescriptionDraftRequestValidator>();
        services.AddScoped<IValidator<Organisations.OrganisationRequest>, Organisations.OrganisationRequestValidator>();
        services.AddScoped<IValidator<Organisations.OrganisationStatementRequest>, Organisations.OrganisationStatementRequestValidator>();
        services.AddScoped<IValidator<Organisations.ConfirmationCodeRequest>, Organisations.ConfirmationCodeRequestValidator>();
        services.AddScoped<IValidator<Organisations.ConfirmationRequest>, Organisations.ConfirmationRequestValidator>();
        services.AddScoped<IValidator<Mps.MpTakeoverRequest>, Mps.MpTakeoverRequestValidator>();
        services.AddScoped<IValidator<Mps.MpRegistrationSignInRequest>, Mps.MpRegistrationSignInRequestValidator>();
        services.AddScoped<IValidator<Mps.MpOfficeAcceptanceRequest>, Mps.MpOfficeAcceptanceRequestValidator>();
        services.AddScoped<IValidator<Mps.MpOfficeInvitationRequest>, Mps.MpOfficeInvitationRequestValidator>();
        services.AddScoped<IValidator<Mps.MpResponseRequest>, Mps.MpResponseRequestValidator>();
        services.AddScoped<IValidator<Comments.CommentRequest>, Comments.CommentRequestValidator>();
        services.AddScoped<IValidator<Digests.CancelDigestRequest>, Digests.CancelDigestRequestValidator>();
        services.AddScoped<IValidator<Digests.MpMailFrequencyRequest>, Digests.MpMailFrequencyRequestValidator>();
        services.AddScoped<IValidator<Digests.MpMailExtraRequest>, Digests.MpMailExtraRequestValidator>();
        services.AddScoped<IValidator<Digests.MpMailTokenRequest>, Digests.MpMailTokenRequestValidator>();
        services.AddScoped<IValidator<Digests.IntroductionRequest>, Digests.IntroductionRequestValidator>();
        services.AddScoped<IValidator<Digests.SuppressRequest>, Digests.SuppressRequestValidator>();
        services.AddScoped<IValidator<Digests.UnsuppressRequest>, Digests.UnsuppressRequestValidator>();
        services.AddScoped<IValidator<Alerts.ChooseAlertsRequest>, Alerts.ChooseAlertsRequestValidator>();
        return services;
    }
}
