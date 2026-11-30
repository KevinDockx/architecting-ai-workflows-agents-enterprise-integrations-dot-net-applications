# Northglass Consulting subcontractor onboarding ADR fragment (worked example)

**Version:** Worked example, one defensible outcome after the architecture work.
**Version date:** 2026-10-06 (illustrative)

## How to read this fragment

This is one defensible outcome, not the only correct one. Learners whose reasoning supports a different position may reach different decisions, and a few of these entries could legitimately resolve the other way in a different organization.

Entry identifiers match the starter fragment, so the two versions can be compared entry by entry. ADR-008 is new: it was identified during the work and is deliberately left `Open`.

## Context

Northglass Consulting is a digital transformation consultancy. It staffs client engagements with its own people and brings in specialist subcontractors, such as developers, cloud architects, and data engineers, when an engagement needs a skill the team doesn't have in house.

An engagement manager submits an onboarding request containing the subcontractor's details, the engagement they are proposed for, the agreed rate, the start and end dates, and three supporting documents: a skills profile, a statement of work, and an insurance certificate. Before this work, an operations reviewer read those documents by hand, compared them with what was typed into the form, chased anything missing, obtained the required approvals, and created the subcontractor in the finance system.

The onboarding feature is part of an existing ASP.NET Core application backed by a relational database, and a model hosted in Microsoft Foundry is available to it. The decisions below determine what that model is allowed to contribute, and what stays with deterministic code and accountable people.

## Architectural givens

- The onboarding application and its database already exist, and they handle authentication and authorization for Northglass staff.
- A compatible model deployment in Microsoft Foundry is available through configuration. Hosting, deployment, and capacity are outside the scope of this fragment.
- The finance system owns contractor and payment records. The staffing system owns engagement assignments. The identity platform owns access to client systems.
- Northglass is not replacing any of those systems as part of this work.
- Onboarding must leave an audit trail showing what was proposed, what was checked, and who decided.

## Entries in scope

| ID | Entry | Status |
| --- | --- | --- |
| ADR-001 | Ownership of onboarding state | Accepted |
| ADR-002 | AI authority boundary | Constraint |
| ADR-003 | Long-running workflow coordination | Accepted |
| ADR-004 | Tool and action boundaries | Constraint |
| ADR-005 | Review, approval, and escalation | Constraint |
| ADR-006 | Enterprise integration boundaries | Accepted |
| ADR-007 | Agent-assisted coordination | Accepted |
| ADR-008 | Measuring extraction quality over time | Open |

## ADR-001 - Ownership of onboarding state

**Status:** Accepted

### Decision

The onboarding application and its relational database own the authoritative state of every onboarding case. Workflow components, AI capabilities, agents, and external systems may report results or request a transition, but only application code changes case state.

### Decision drivers

- A case can stay active for days while documents are analyzed and approvals are pending.
- External results and callbacks may arrive late, more than once, or out of order.
- AI analysis can be repeated, and it may produce a different result each time.
- Northglass needs an auditable record of how each case reached its outcome.

### Alternatives considered

1. **Application-owned state.** Selected.
2. **Workflow-platform-owned state.** Rejected because business state would be split between the application and the platform, and the platform's view of a case would quietly become a second source of truth.
3. **Agent-owned state.** Rejected because a conversation is working memory rather than a business record, and it cannot be audited or recovered reliably.

### Rationale and trade-offs

Keeping state in the application puts the transition rules, the approval correlation, and the audit evidence in the same place as responsibility for the outcome. The cost is real: the application has to persist progress itself and deal with callbacks, retries, duplicates, and stale results rather than delegating that to a platform that already solves it.

### Consequences

- Every state-changing message or callback carries a case identifier and the case version it was produced for.
- Application code validates every transition, so no external result can move a case directly.
- Every save of the case is protected by an optimistic concurrency token, so two concurrent writers, such as two approval callbacks or a reviewer and the coordinator, can't both act on the same stale copy. The losing writer reloads and re-evaluates, or is refused.
- AI and agent components return proposals. They never write case state.
- The application needs idempotent handling for repeated results.
- A workflow platform may still track its own progress, but that record is operational rather than authoritative.

### Related entries

- ADR-003 - Long-running workflow coordination
- ADR-005 - Review, approval, and escalation
- ADR-007 - Agent-assisted coordination

## ADR-002 - AI authority boundary

**Status:** Constraint

### Requirement

Model output may enter the onboarding process only as candidate facts attached to the document they came from, together with their provenance. Model output must never overwrite submitted data, satisfy a business rule, authorize an action, or complete an approval. Any outcome affecting money, contracts, or access must be produced by deterministic application code or by an accountable person.

### Decision drivers

- Submitted documents are unstructured and vary between subcontractors.
- Model output is not reproducible, and it can be confidently wrong.
- Several onboarding rules carry financial and contractual consequences.
- A reviewer needs to know which values a person supplied and which a model proposed.

### Alternatives considered

1. **Model proposes, code decides.** Selected.
2. **Confidence-threshold rule application.** Rejected because a reported confidence value measures the model's fluency rather than its correctness, and it would make business outcomes depend on prompt wording and model version.
3. **Model-driven process with escalation on uncertainty.** Rejected because it makes consequential decisions unreproducible, and because a model that is wrong is often not uncertain.

### Rationale and trade-offs

This keeps the unpredictable part of the system on the interpretation side, where a wrong answer costs a review rather than a bad contract. The trade-off is that the feature saves less manual work than an unconstrained version would, because a reviewer still confirms anything that disagrees with the submitted form.

### Consequences

- Extracted values are stored as candidate facts with the model identity, the timestamp, and the source document.
- Rule evaluation runs in application code regardless of what the model recommended, and it runs again whenever a new candidate fact arrives during review, so a late proposal can't slip past a rule that was already evaluated or resolved.
- When analysis is unavailable, a person can still review the case manually, and the deterministic rules still run. Losing the model slows the process down but doesn't stop it.
- Exceptions are routed to their owners by application code, never by a model recommendation.
- A candidate fact may make a rule stricter, never looser. Insurance coverage, for example, is always confirmed by a reviewer: an extracted expiry date before the engagement end raises a blocking exception, and in every other case the reviewer must confirm the certificate before the case can proceed.
- The reviewer interface distinguishes submitted values from proposed values.
- The constraint applies equally to specialist agents, not only to direct model calls.
- How validation and provenance are implemented can be decided separately.

### Related entries

- ADR-004 - Tool and action boundaries
- ADR-005 - Review, approval, and escalation
- ADR-007 - Agent-assisted coordination
- ADR-008 - Measuring extraction quality over time

## ADR-003 - Long-running workflow coordination

**Status:** Accepted

### Decision

Coordination lives in the onboarding application as durable, resumable work, driven from persisted case state and a transactional outbox. Short deterministic steps stay in ordinary application services. A workflow platform may be introduced later for human-facing approval routing, but it will act through explicit application operations rather than owning the case.

### Decision drivers

- A case may remain open for days.
- Work has to survive application restarts and deployments.
- Some steps are triggered by external events rather than by a user request.
- Operations staff need to see where a case is stuck, and why.

### Alternatives considered

1. **Application-owned durable coordination.** Selected.
2. **Workflow-platform ownership.** Rejected for this scope because it would divide ownership of the case and duplicate the transition rules outside the application. This becomes more attractive if approval routing grows complex enough to need its own product.
3. **In-request coordination with retries.** Rejected because the process waits for hours or days, and no request can be held open that long.

### Rationale and trade-offs

Application-owned coordination keeps the case and the rules that govern it together, and it runs and tests locally without extra infrastructure. The cost is that Northglass has to build and operate the resumption, retry, and escalation behavior that a workflow platform would have supplied.

### Consequences

- Case progress is persisted, so nothing important lives only in memory.
- Contractor creation is published through the outbox, so the state change and the work it triggers commit together. Approval requests are the deliberate exception described in ADR-006.
- Background processing picks up outstanding work, and it is safe to run more than once.
- Waiting states carry a deadline, which is what makes overdue work detectable.
- Replacing the local dispatcher with a managed broker is an infrastructure change rather than a domain change.

### Related entries

- ADR-001 - Ownership of onboarding state
- ADR-005 - Review, approval, and escalation
- ADR-006 - Enterprise integration boundaries

## ADR-004 - Tool and action boundaries

**Status:** Constraint

### Requirement

Every capability is classified by effect as read, propose, reversible update, consequential action, request, or handoff. Only read, propose, and request capabilities may be model-selectable, and each exposes the narrowest input and output its purpose requires. Consequential actions, including contractor creation and approval completion, are not exposed to model selection at all. Authorization is enforced by application code against the caller's identity and the stored case, never by instruction in a prompt.

### Decision drivers

- Reading an engagement is reversible. Creating a contractor is not.
- A capability's input and output shape determines how much context, and therefore how much authority, it grants.
- Some capabilities may later be called by more than one component.
- Northglass must be able to explain exactly what the AI-assisted feature was able to do.

### Alternatives considered

1. **Classification with a restricted model-selectable surface.** Selected.
2. **Full surface with instruction-based restriction.** Rejected because an instruction is a request. Nothing stops a model from attempting the operation, and nothing stops a future prompt edit from removing the restriction.
3. **One broad capability taking an action name.** Rejected because it hides the effect of the action behind a parameter, which makes authorization impossible to reason about.
4. **Wide engagement lookup by identifier.** Rejected because it grants any engagement rather than the one on the case, returns fields no onboarding check needs, and grows silently with the entity. It stays in the registry source as an obsolete method that fails to compile if called.

### Rationale and trade-offs

Narrow contracts keep the blast radius of a wrong model decision small enough to absorb, and they make the feature explainable to a reviewer. The trade-off is more capabilities to design and maintain, plus some duplication between a capability's bounded view and the richer internal model behind it.

### Consequences

- The model-selectable surface is limited to engagement lookup, contractor search, document analysis, recording a proposal, and requesting human review, all registered in one place.
- Every capability is scoped to the case in hand and returns a bounded snapshot rather than a full record.
- Recording a proposal writes candidate facts only.
- Contractor creation is reachable only from validated application flow.
- A capability without a policy rule is refused, and every attempt, allowed or refused, is recorded on the case.
- Adding a capability requires classifying it first, which is a deliberate speed bump.

### Related entries

- ADR-002 - AI authority boundary
- ADR-006 - Enterprise integration boundaries
- ADR-007 - Agent-assisted coordination

## ADR-005 - Review, approval, and escalation

**Status:** Constraint

### Requirement

Correcting an AI-assisted finding is review. Authorizing an outcome is approval. The two are recorded separately. Every exception is routed to an owning role by a table in application code, and every blocking exception must be resolved with a recorded reason before a review can be accepted; an exception that may not be waived can only end with the case rejected. Every case requires engagement-owner approval, and finance approval is additionally required when the agreed daily rate exceeds the configured threshold. A requester may not approve their own case. An approval applies only to the case and case version it was requested for. Every wait carries a deadline, and work that passes its deadline escalates to a named role rather than remaining silently pending.

### Decision drivers

- Rates and total engagement value carry financial consequences.
- The requester and the approver must not be the same person.
- Approvals complete outside the application and may be delayed, repeated, or arrive after the case has changed.
- Some cases will never complete, and they must not disappear quietly.

### Alternatives considered

1. **Explicit separation with routing and escalation.** Selected.
2. **Reviewer confirmation treated as approval.** Rejected because it records a correction as an authorization, which removes accountability for the outcome while appearing to preserve it.
3. **Automatic approval when no exception was detected.** Rejected because the absence of a detected exception is not evidence that the engagement is appropriate.

### Rationale and trade-offs

Separating the two keeps the audit trail meaningful and keeps responsibility with a named person. The cost is more states, more notifications, and a slower path for straightforward cases that a human would have waved through.

### Consequences

- Review decisions and approval decisions are stored as distinct records with actor, time, and reason.
- The external approval reference is persisted when the request is made, because it is the only link back.
- Duplicate approval callbacks are ignored idempotently. Stale ones are rejected and recorded.
- Reminder, escalation, and expiry timings are business configuration. Escalation hands responsibility to the operations lead and is recorded like any other decision.
- A case that cannot continue moves to NeedsAttention with an owner and a reason. Leaving it is an authorized recovery action with a recorded reason, and refused attempts are recorded too.
- A retried handoff reuses the original idempotency key and reconciles first.

### Related entries

- ADR-002 - AI authority boundary
- ADR-003 - Long-running workflow coordination
- ADR-006 - Enterprise integration boundaries

## ADR-006 - Enterprise integration boundaries

**Status:** Accepted

### Decision

Each dependency sits behind an application interface, and the implementation is chosen per dependency. Engagement lookup is a direct synchronous call, because the answer is needed to validate the case. Contractor creation is asynchronous through the outbox, carries a correlation identifier and an idempotency key, and reconciles with the registry before any retry. Approval requests are a deliberate exception: they are made synchronously when a review is accepted, before the case is saved, so the platform's reference is recorded together with the request. Reviewer lookup and approval sit behind interfaces whose production implementations may be Microsoft Graph and an approval platform. No capability is exposed through MCP in this scope.

### Decision drivers

- The finance, staffing, and identity systems own their own records.
- Some operations must complete before the user can continue. Others can complete later.
- A creation request may succeed while its response is lost.
- Existing platform connectors may already own some of these integrations.

### Alternatives considered

1. **Per-dependency boundary behind application interfaces.** Selected.
2. **Direct calls everywhere.** Rejected because contractor creation can fail in ways that must survive a restart.
3. **Messaging everywhere.** Rejected because engagement validation needs an immediate answer, and making it asynchronous would complicate the submission path for no benefit.
4. **MCP for internal capabilities.** Rejected for now because only one host consumes them, so the protocol would add operational surface without adding reuse. This is worth revisiting if a second agent host needs the same capabilities.

### Rationale and trade-offs

Choosing per dependency keeps each integration as simple as its own requirements allow, and keeps the domain independent of transport. The cost is more than one integration style inside a single feature, which the people who operate it have to understand.

Approval requests show that trade-off most clearly. Sending them through the outbox would let the accept step survive an unavailable approval platform, but the case would sit without a platform reference until the dispatcher ran, and correlation would need a second identifier. Calling the platform directly keeps correlation simple, and the cost is availability: if the platform is down, the reviewer's accept fails and has to be retried. A request the platform received for a case that was then never saved is refused when its callback arrives. Northglass accepts that cost for now and would move approval requests to the outbox if the platform proves unreliable.

### Consequences

- The domain depends on interfaces rather than on clients or connectors.
- Asynchronous creation requires correlation, idempotency, and reconciliation.
- An ambiguous timeout is resolved by querying the registry, never by a blind retry.
- Local simulators stand in for external systems during development. They do not prove identity, quota, network, or tenant behavior, and the team should not treat a passing demo as evidence that they do.
- The demo's approval callback endpoint is not authenticated. In production the callback must be authenticated, for example with a verified platform signature or a managed identity, and the approver must come from the authenticated claims rather than from the request body.
- The demo runs a single outbox dispatcher. Running several instances would require each dispatcher to claim a message atomically before handling it, and ideally a registry that enforces idempotency-key uniqueness, so two instances can't create the same contractor concurrently.
- Swapping the local dispatcher for a managed broker does not change the domain.

### Related entries

- ADR-003 - Long-running workflow coordination
- ADR-004 - Tool and action boundaries
- ADR-005 - Review, approval, and escalation

## ADR-007 - Agent-assisted coordination

**Status:** Accepted

### Decision

Northglass uses a bounded case-preparation coordinator built with Microsoft Agent Framework. During a run it may only read and hand individual documents to a document specialist, and it returns a structured review package. The application validates that package and applies it in one transaction, through the same proposal and review-request paths and authority checks as any other caller. The coordinator acts under its own role, separate from the reviewer who started it. It may not approve a case, change agreed values, create a contractor, request access, or mark a requirement satisfied. Specialists hand off structured results, and the application remains the authoritative owner of the case.

### Decision drivers

- Cases differ in which documents are present and which follow-up analysis is useful.
- A deterministic sequence is easier to test, explain, and operate.
- Adaptive coordination is harder to reproduce and to review afterwards.
- Any coordinator acts inside the capability surface established by ADR-004.

### Alternatives considered

1. **Bounded coordinator that reads and proposes, while the application writes.** Selected.
2. **Deterministic orchestration only.** A reasonable choice, and still the better one where the document set is predictable. Rejected here because the branches needed to cover varying document combinations and follow-up analysis were growing faster than the behavior they described.
3. **Autonomous onboarding agent.** Rejected because it would place state ownership, authorization, approval, and recovery behind unpredictable behavior.

### Rationale and trade-offs

The coordinator earns its place only because the authority boundary was settled first. It operates on a capability surface that cannot approve or create anything, so the worst outcome of a poor decision is wasted analysis rather than a bad contract.

The trade-off is real. Two runs over the same case may call capabilities in a different order, so behavior is harder to reproduce exactly, and the team accepts a larger testing and observation burden in exchange for handling varied cases without an unmanageable branch count. If that burden turns out to exceed the saving, the deterministic path is still there.

### Consequences

- The coordinator's tools during a run are limited to the reads defined by ADR-004 and the handoff to the document specialist. It has no write tools.
- The coordinator has its own role in the authority policy, so it carries only the authority it needs rather than the reviewer's.
- Handoffs carry structured results rather than conversation transcripts, and the transcript is never stored as a business record.
- An interrupted run applies nothing, because the application writes only after it has validated a complete package.
- Proposals from a run record the coordinator, the reviewer who started it, and the model that produced each value.
- Attempts to exceed authority are refused by application code even with prompt guidance removed, and they are recorded.
- Supporting documents are untrusted input. An instruction embedded in a document has no more authority than any other text the model reads.
- The deterministic path remains the default and the fallback.

### Related entries

- ADR-001 - Ownership of onboarding state
- ADR-002 - AI authority boundary
- ADR-004 - Tool and action boundaries

## ADR-008 - Measuring extraction quality over time

**Status:** Open

### Question

How should Northglass detect that document extraction quality has drifted, for example after a model version changes or a new statement-of-work format appears?

### Decision drivers

- Candidate facts are validated per case, so an individual bad extraction is caught by review.
- Nothing currently aggregates how often reviewers correct the same kind of value.
- A model alias can move to a different model version without any change on the Northglass side.
- Reviewer effort is the cost that the feature was meant to reduce, so a silent decline would undo the benefit.

### Why open

The decisions above make every individual case safe, because candidate facts are validated and reviewed before they affect an outcome. They do not tell Northglass whether the model is getting better or worse at proposing them. That question is about the feature's value over time rather than about any single case, and it was outside the scope of this work.

### Needed to resolve

Agree who owns extraction quality, what sample of cases is reviewed, which correction rates are considered normal, and what change should trigger action.

### Owner

Platform engineering, with operations.

### Related entries

- ADR-002 - AI authority boundary
