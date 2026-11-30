namespace NorthglassOnboarding.Application.Capabilities;

/// <summary>
/// What a capability changes, and how hard that change is to undo. The
/// classification
/// decides what a model may select, not how convenient the capability would be.
/// </summary>
public enum CapabilityEffect
{
    /// <summary>Returns information. Changes nothing.</summary>
    Read,

    /// <summary>Adds a suggestion beside authoritative data. A person decides
    /// what to do with it.</summary>
    Propose,

    /// <summary>Changes state in a way that can be put back.</summary>
    ReversibleUpdate,

    /// <summary>Changes state that is expensive or impossible to undo, such as
    /// creating a contractor.</summary>
    ConsequentialAction,

    /// <summary>Asks a person or another system to do something. The request is
    /// not the outcome.</summary>
    Request,

    /// <summary>Passes ownership of a piece of work to someone else.</summary>
    Handoff
}

/// <summary>What happened when a capability was called.</summary>
public enum CapabilityOutcome
{
    /// <summary>The caller was allowed and the capability did its
    /// job.</summary>
    Completed,

    /// <summary>The application refused: the caller, the case or the input did
    /// not allow it.</summary>
    Rejected,

    /// <summary>The caller was allowed, but something the capability depends on
    /// could not deliver.</summary>
    Failed
}

/// <summary>The roles people hold in the onboarding process.</summary>
public enum CallerRole
{
    EngagementManager,
    OperationsReviewer,
    FinanceApprover,

    /// <summary>Where overdue approvals are escalated. Holds no
    /// capability.</summary>
    OperationsLead,

    /// <summary>
    /// Not a person. The case-preparation coordinator and its document
    /// specialist act in this role,
    /// always for the operations reviewer who started the run. It may read,
    /// propose and request
    /// review, and nothing else.
    /// </summary>
    CasePreparationAgent
}
