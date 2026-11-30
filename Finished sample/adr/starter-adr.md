# Northglass Consulting subcontractor onboarding ADR fragment (starter)

**Version:** Starter fragment, issued before the architecture work begins.
**Version date:** 2026-10-05 (illustrative)

## How to read this fragment

The five required components appear as follows. **Context** is the scenario and architectural givens below. **Entries in scope** is the index table. Each entry then carries its **question, decision, or constraint**, its **rationale and trade-offs**, and its **status**. For an entry that is still `Open`, the rationale is split into `Why open` and `Needed to resolve`, so the reason for the delay and the work required to settle it stay separate.

Entry identifiers are stable. The same identifiers appear in the worked example, so you can compare the two versions entry by entry.

## Context

Northglass Consulting is a digital transformation consultancy. It staffs client engagements with its own people and brings in specialist subcontractors, such as developers, cloud architects, and data engineers, when an engagement needs a skill the team doesn't have in house.

An engagement manager submits an onboarding request containing the subcontractor's details, the engagement they are proposed for, the agreed rate, the start and end dates, and three supporting documents: a skills profile, a statement of work, and an insurance certificate. Today an operations reviewer reads those documents by hand, compares them with what was typed into the form, chases anything missing, obtains the required approvals, and finally creates the subcontractor in the finance system.

Northglass wants to use AI to reduce that administrative work. The onboarding feature is part of an existing ASP.NET Core application backed by a relational database, and a model hosted in Microsoft Foundry is available to it. The process involves people, several systems Northglass does not own, and a small number of actions that are expensive to get wrong.

Three roles matter:

- The **engagement manager** submits the request and owns the business need.
- The **operations reviewer** resolves missing or inconsistent information.
- The **finance approver** authorizes rates and engagement values above an agreed threshold.

## Architectural givens

These are settled before the work starts. They are not decisions learners need to make.

- The onboarding application and its database already exist, and they handle authentication and authorization for Northglass staff.
- A compatible model deployment in Microsoft Foundry is available through configuration. Hosting, deployment, and capacity are outside the scope of this fragment.
- The finance system owns contractor and payment records. The staffing system owns engagement assignments. The identity platform owns access to client systems.
- Northglass is not replacing any of those systems as part of this work.
- Onboarding must leave an audit trail showing what was proposed, what was checked, and who decided.

## Entries in scope

| ID | Entry | Status |
| --- | --- | --- |
| ADR-001 | Ownership of onboarding state | Open |
| ADR-002 | AI authority boundary | Open |
| ADR-003 | Long-running workflow coordination | Open |
| ADR-004 | Tool and action boundaries | Open |
| ADR-005 | Review, approval, and escalation | Open |
| ADR-006 | Enterprise integration boundaries | Open |
| ADR-007 | Agent-assisted coordination | Open |

## ADR-001 - Ownership of onboarding state

**Status:** Open

### Question

Which component owns the authoritative state of a subcontractor onboarding case?

### Decision drivers

- A case can stay active for days while documents are analyzed and approvals are pending.
- External results and callbacks may arrive late, more than once, or out of order.
- AI analysis can be repeated, and it may produce a different result each time.
- Northglass needs an auditable record of how each case reached its outcome.

### Alternatives under consideration

1. The onboarding application and its database own the state.
2. The approval or workflow platform owns the state.
3. The agent runtime, or the conversation it maintains, owns the state.

### Why open

The application already stores onboarding requests. Once AI analysis, an approval platform, and the contractor registry all take part in the same case, it is no longer obvious which of them is allowed to change it.

### Needed to resolve

Determine which component can enforce valid transitions, correlate external results back to the right case, recover interrupted work after a restart, and retain evidence independently of the model.

### Related entries

- ADR-003 - Long-running workflow coordination
- ADR-007 - Agent-assisted coordination

## ADR-002 - AI authority boundary

**Status:** Open

### Question

What may the model infer, propose, or execute in the onboarding process, and what must never depend on it?

### Decision drivers

- Submitted documents are unstructured and vary between subcontractors.
- Model output is not reproducible, and it can be confidently wrong.
- Several onboarding rules carry financial and contractual consequences.
- A reviewer needs to know which values a person supplied and which a model proposed.

### Alternatives under consideration

1. The model proposes candidate facts, and deterministic code decides outcomes.
2. The model applies rules directly when its reported confidence is high enough.
3. The model drives the process and involves a person only when it is uncertain.

### Why open

Northglass wants AI to reduce manual work, but it has not agreed where a model's output is allowed to affect a business outcome.

### Needed to resolve

Establish which onboarding steps require reproducible outcomes, and what evidence a reviewer needs in order to accept or correct a proposal.

### Related entries

- ADR-004 - Tool and action boundaries
- ADR-005 - Review, approval, and escalation
- ADR-007 - Agent-assisted coordination

## ADR-003 - Long-running workflow coordination

**Status:** Open

### Question

What should remain ordinary application logic, and what should become durable, long-running coordination?

### Decision drivers

- A case may remain open for days.
- Work has to survive application restarts and deployments.
- Some steps are triggered by external events rather than by a user request.
- Operations staff need to see where a case is stuck, and why.

### Alternatives under consideration

1. Application-owned coordination driven from durable state and background processing.
2. A workflow platform that orchestrates the steps.
3. Coordination inside the request pipeline, with retries.

### Why open

Onboarding waits on document analysis, a reviewer, an approver, and an external system. Northglass has not decided where that waiting is coordinated, or who is responsible when it never ends.

### Needed to resolve

Confirm which steps genuinely wait, how long each may reasonably wait, and what must happen when a step never completes.

### Related entries

- ADR-001 - Ownership of onboarding state
- ADR-006 - Enterprise integration boundaries

## ADR-004 - Tool and action boundaries

**Status:** Open

### Question

Which capabilities may the AI-assisted parts of the feature call, and what authority should each one carry?

### Decision drivers

- Reading an engagement is reversible. Creating a contractor is not.
- A capability's input and output shape determines how much context, and therefore how much authority, it grants.
- Some capabilities may later be called by more than one component.
- Northglass must be able to explain exactly what the AI-assisted feature was able to do.

### Alternatives under consideration

1. Classify capabilities by effect, and expose only read and propose operations to the model.
2. Expose the full set of onboarding operations and rely on instructions to restrict their use.
3. Expose one broad capability that accepts an action name and parameters.

### Why open

The feature needs to read engagement requirements, look for an existing contractor, and record what it found. The authority attached to each of those has not been agreed.

### Needed to resolve

Classify every onboarding capability by what it changes and how hard that change is to undo, then decide which classes may be model-selectable at all.

### Related entries

- ADR-002 - AI authority boundary
- ADR-006 - Enterprise integration boundaries
- ADR-007 - Agent-assisted coordination

## ADR-005 - Review, approval, and escalation

**Status:** Open

### Question

Which onboarding decisions require a person, and how are review, approval, exceptions, and escalation handled?

### Decision drivers

- Rates and total engagement value carry financial consequences.
- The requester and the approver must not be the same person.
- Approvals complete outside the application and may be delayed.
- Some cases will never complete, and they must not disappear quietly.

### Alternatives under consideration

1. Separate review from approval, with explicit routing and escalation.
2. Treat a reviewer's confirmation as approval.
3. Approve automatically when no exception was detected.

### Why open

Northglass has informal review habits, but no agreed boundary between correcting information and authorizing an outcome.

### Needed to resolve

Agree which roles own which decisions, which thresholds require finance approval, and how long each wait may last before it escalates.

### Related entries

- ADR-002 - AI authority boundary
- ADR-003 - Long-running workflow coordination

## ADR-006 - Enterprise integration boundaries

**Status:** Open

### Question

How should the onboarding feature connect to engagement data, reviewer identity, approvals, and the contractor record in the finance system?

### Decision drivers

- The finance, staffing, and identity systems own their own records.
- Some operations must complete before the user can continue. Others can complete later.
- A creation request may succeed while its response is lost.
- Existing platform connectors may already own some of these integrations.

### Alternatives under consideration

1. Direct API calls from the application.
2. Asynchronous messaging for work that is allowed to complete later.
3. Platform connectors or workflows, where the platform already owns the integration.
4. An MCP-style boundary for capabilities shared across several agent hosts.

### Why open

More than one integration style is available, and Northglass has not agreed which boundary suits each dependency or who owns it when it fails.

### Needed to resolve

For each dependency, determine who needs the answer and when, who owns the integration, and what must happen when it fails or answers ambiguously.

### Related entries

- ADR-003 - Long-running workflow coordination
- ADR-004 - Tool and action boundaries

## ADR-007 - Agent-assisted coordination

**Status:** Open

### Question

Does the onboarding feature need agent-assisted coordination, and if it does, what may a coordinator decide?

### Decision drivers

- Cases differ in which documents are present and which follow-up analysis is useful.
- A deterministic sequence is easier to test, explain, and operate.
- Adaptive coordination is harder to reproduce and to review afterwards.
- Any coordinator would act inside whatever capability surface ADR-004 settles.

### Alternatives under consideration

1. Deterministic orchestration only.
2. A bounded coordinator that selects among permitted analytical capabilities.
3. An autonomous agent that owns the onboarding process.

### Why open

Document combinations vary between cases, so a fixed analysis sequence may not fit every case. Whether that variation is large enough to justify an agent has not been assessed.

### Needed to resolve

Establish how much the useful analysis sequence actually varies in practice, and whether adaptive selection saves enough work to justify less predictable behavior.

### Related entries

- ADR-001 - Ownership of onboarding state
- ADR-002 - AI authority boundary
- ADR-004 - Tool and action boundaries
