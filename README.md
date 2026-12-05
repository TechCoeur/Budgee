# Budgee
A smart, gamified budgeting app that helps you manage debts, control spending, plan payments, and grow savings—one step at a time.

## Initial MVP foundation

Flutter/Dart/Riverpod mobile app, ASP.NET Core .NET 10 modular monolith, Supabase PostgreSQL/Auth, EF Core/Npgsql, and a Render Docker blueprint. Manual entry; PHP and Asia/Manila; online-first writes. Firebase FCM, weekly reports, and gamification follow the financial foundation.

Implemented in this first slice:
- Email/password authentication through Supabase, with native secure session storage.
- Opening confirmed cash, protected buffer, and planned savings.
- Expected income schedules (weekly, biweekly, semimonthly, monthly, or one-off), with explicit receipt confirmation.
- Debts with balance, interest information, minimum payment, and a next due date.
- Recurring essential/discretionary expenses, virtual reservations, and partial payment recording.
- A deterministic 30-day forecast, safe-to-spend breakdown, due-date shortages, and cautious savings guidance.
- User ownership enforced in the API and PostgreSQL RLS; atomic financial mutations with durable idempotency keys and audit records.
- Mobile Home / Plan / Goals / Finance / More navigation, with income sources, debts, and expenses grouped under Finance; wallet preferences and reasoned cash corrections; original Budgee/TechCoeur logos, Poppins headings and Inter body typography, empty/loading/error states, and financial entry forms.

This is a development foundation, not a completed or production-certified MVP. Editing, reversals, plan allocation overrides, recurrence maintenance, savings goals and export/deletion remain on the roadmap. Password recovery and session isolation are implemented in BG-10, with real-provider/native closeout still required; see [BG-10 validation](docs/bg-10-validation.md). See [requirements coverage](docs/requirements-coverage.md).

## Start here

Install the SDKs listed in [development](docs/development.md), put `dotnet`, `flutter`, and `dart` on `PATH`, and start Docker. From the repository root, run `bash scripts/validate-foundation.sh` for locked restores, Release build/tests, migration drift/script checks, Flutter formatting, analysis and widget tests. Run the optional [container smoke check](docs/development.md#container-and-migration-smoke-check) to verify the deployable image against disposable PostgreSQL.

1. [Local setup and tests](docs/development.md)
2. [Architecture and financial decisions](docs/architecture.md)
3. [API contract and examples](docs/api.md)
4. [Supabase and Render deployment](docs/deployment.md)
5. [Requirements/design review and next steps](docs/requirements-coverage.md)
6. [Validation results and platform limits](docs/validation.md)
7. [Budgee Signature branding and reusable emails](docs/budgee-signature.md)

Reference copies of the supplied [BRD](docs/reference/Budgee_Business_Requirements_Document.md), [technical specification](docs/reference/Budgee_Technical_Specifications.md), and [Figma export](docs/design/Budgee.fig) are retained unchanged. The old TypeScript API recommendation is superseded by the approved C# stack; the original document is preserved.

## Layout

```text
mobile/budgee_app/            Flutter app and tests, Android/iOS runners
backend/Budgee.Api/           HTTP host, JWT authentication, versioned endpoints
backend/Budgee.Application/   Financial commands and persistence contracts
backend/Budgee.Domain/        Identity, income, obligations, planning, audit modules
backend/Budgee.Infrastructure/EF Core/Npgsql, transactions, RLS migrations
backend/Budgee.Tests/         Financial rules and PostgreSQL/API integration tests
database/                    Role bootstrap (no credentials)
docs/                        Architecture, setup, contracts, source references
render.yaml                  Deployment blueprint (manual secret configuration)
.github/workflows/ci.yml     Build, lint, and automated tests
scripts/                    Reproducible foundation and container validation
```
