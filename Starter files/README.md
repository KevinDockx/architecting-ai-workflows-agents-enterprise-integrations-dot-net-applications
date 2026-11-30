# Northglass Onboarding - starter codebase

This is the **pre-AI baseline** for the course *Architecting AI Workflows, Agents, and
Enterprise Integrations for .NET Applications*. It is the application as it exists
before any architectural decision in the course has been made.

There is **no AI anywhere in this solution**: no model call, no `IChatClient`, no agent,
no outbox, and no integration with an external system. Those are introduced in later
modules, in the cumulative codebase. Leave this folder as the untouched starting point.

## What the application does

Northglass Consulting staffs client engagements with specialist subcontractors.

1. An engagement manager submits an onboarding request: the subcontractor's details,
   the engagement they are joining, the agreed daily rate and dates, and three plain-text
   supporting documents.
2. An operations reviewer opens the case, reads each document, and compares it with the
   submitted form and the engagement reference data **by eye**.
3. The reviewer accepts or rejects the case. The decision is recorded against the case.

Every step is manual on purpose. Nothing is parsed, extracted, compared, or summarised
automatically. Supporting documents are plain text, so no part of the course ever has to
deal with PDF parsing.

## Prerequisites

- .NET SDK **10.0.401** (pinned in `global.json` with `rollForward: latestPatch`).

That is all the pre-AI starter needs. The database is a local SQLite file that the
application creates and seeds on startup, so there is no separate database step.

To follow the later model-call demos, familiarity with Microsoft Foundry and an Azure
subscription are also prerequisites. Run the supplied [Azure setup](azure/README.md)
once to create the course resources and configure the `Foundry` user secrets. You can
prepare those while exploring this starter; no Azure resources are used by the baseline.

## Running it

```bash
cd src/NorthglassOnboarding.Web
dotnet run
```

Then open the URL the console prints (`http://localhost:5015` with the default profile).

| Page | What it shows |
| --- | --- |
| `/Cases` | All onboarding cases with reference, subcontractor, engagement, status and submitted date |
| `/Cases/Submit` | The submission form, including the three plain-text document uploads |
| `/Cases/Details/{id}` | The manual review screen |

Sample documents and the exact form values that go with them are in [samples](./samples/README.md).
The `mismatch-case` set is the interesting one: the statement of work quotes a daily rate
of 950 against a submitted value of 850, and the insurance certificate expires before the
engagement ends. A reviewer has to notice both of those unaided.

## Running the tests

```bash
dotnet test
```

## Solution layout

```
NorthglassOnboarding.sln
├── src/
│   ├── NorthglassOnboarding.Application     Domain model and application services. No EF Core dependency.
│   ├── NorthglassOnboarding.Infrastructure  EF Core DbContext, repositories, seeding.
│   └── NorthglassOnboarding.Web             Razor Pages UI and composition root.
├── tests/
│   └── NorthglassOnboarding.Tests           xUnit tests.
└── samples/                                 Plain-text document sets for the demo.
```

`NorthglassOnboarding.Application` holds the model and the behaviour, and knows nothing
about EF Core or the web. That is where document analysis will attach later in the course.

## The domain

`OnboardingCase` is the only aggregate root. It owns its `SupportingDocument` and
`ReviewDecision` children, and it is the only place a status changes. Every state change
goes through a method on the aggregate and increments `Version`, so the application and
its database stay authoritative for onboarding state.

`Engagement` is seeded read-only reference data owned by the staffing side of the
business. A case points at an engagement by identifier and never changes one. Three
engagements are seeded, including **ENG-4471** (Halden Rail, *Senior .NET Engineer*,
maximum daily rate 900, ending 2027-03-31).

The status flow the baseline uses:

```
Submitted ──BeginReview──> NeedsReview ──Accept──> Completed
    │                           │
    └─────────Reject────────────┴──────────────> Rejected
```

`OnboardingStatus` also declares `Analyzing`, `AwaitingApproval`, `Provisioning` and
`NeedsAttention`. Nothing in the baseline reaches those; later modules do.

## Technology choices

| Choice | Version |
| --- | --- |
| Target framework | `net10.0` |
| ASP.NET Core | Framework reference, Razor Pages |
| Microsoft.EntityFrameworkCore.Sqlite | 10.0.12 |
| Microsoft.EntityFrameworkCore.Design | 10.0.12 |
| xUnit | 2.9.3 |

The schema is created with `EnsureCreated` rather than migrations, which keeps first-run
behaviour to a single `dotnet run`. The SQLite file is `northglass-onboarding.db` in the
web project folder and is ignored by Git; delete it to start from a clean database.
