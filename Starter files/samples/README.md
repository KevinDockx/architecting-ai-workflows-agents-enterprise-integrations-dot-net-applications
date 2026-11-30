# Sample documents

Two sets of plain-text documents for the submission form. Both target engagement
**ENG-4471** (Halden Rail), which allows the role *Senior .NET Engineer* at a maximum
daily rate of **900** and ends on **2027-03-31**.

The application never reads these files by itself. A reviewer opens the case and
compares the document text with the submitted form by eye.

## clean-case

Everything agrees. Use these form values:

| Field | Value |
| --- | --- |
| Subcontractor full name | Ida Fernqvist |
| Company name | Fernqvist Software AB |
| Email address | ida@fernqvist.example |
| Engagement | ENG-4471 |
| Proposed role | Senior .NET Engineer |
| Agreed daily rate | 850 |
| Start date | 2026-11-02 |
| End date | 2027-03-31 |

The statement of work quotes the same daily rate of 850, which is below the
engagement maximum, and the insurance certificate is valid until 2027-06-30,
which is after the engagement ends.

## mismatch-case

Two things disagree with the submitted form. Use these form values:

| Field | Value |
| --- | --- |
| Subcontractor full name | Rasmus Tolvanen |
| Company name | Tolvanen Consulting Oy |
| Email address | rasmus@tolvanen.example |
| Engagement | ENG-4471 |
| Proposed role | Senior .NET Engineer |
| Agreed daily rate | 850 |
| Start date | 2026-11-02 |
| End date | 2027-03-31 |

What a reviewer has to spot:

1. **Rate mismatch.** The form says 850, the statement of work says 950. The 950
   figure also exceeds the engagement maximum of 900.
2. **Insurance gap.** The certificate expires on 2026-12-31, months before the
   engagement ends on 2027-03-31.

The skills profile agrees with the form, so only some documents are a problem.
