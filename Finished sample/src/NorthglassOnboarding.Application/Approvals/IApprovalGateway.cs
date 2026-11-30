namespace NorthglassOnboarding.Application.Approvals;

// Production: Power Automate Approvals, or another approval platform, behind
// this interface.
/// <summary>
/// Asks the approval platform for an accountable decision about one version of
/// a case. The
/// platform owns the approval experience; the application stays the system of
/// record and
/// decides whether a decision still applies when it comes back.
/// </summary>
public interface IApprovalGateway
{
    /// <summary>
    /// Requests an approval and returns the platform's reference for it. The
    /// decision itself
    /// arrives later, as a callback that carries this reference.
    /// </summary>
    Task<ApprovalRequestReference> RequestApprovalAsync(ApprovalRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>What the approver is asked to decide, pinned to the case version it
/// was requested for.</summary>
public sealed record ApprovalRequest(Guid CaseId,
    int CaseVersion,
    string CaseReference,
    string ApproverName,
    string ApproverEmail,
    string Summary);

/// <summary>The approval platform's identifier for one request. It is the only
/// link back to the case.</summary>
public sealed record ApprovalRequestReference(string ExternalReference);
