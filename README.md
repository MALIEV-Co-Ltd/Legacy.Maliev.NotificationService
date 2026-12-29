# Legacy.Maliev.NotificationService

[![PR validation](https://github.com/MALIEV-Co-Ltd/Legacy.Maliev.NotificationService/actions/workflows/pr-validation.yml/badge.svg)](https://github.com/MALIEV-Co-Ltd/Legacy.Maliev.NotificationService/actions/workflows/pr-validation.yml)
[![Main CI](https://github.com/MALIEV-Co-Ltd/Legacy.Maliev.NotificationService/actions/workflows/ci-main.yml/badge.svg)](https://github.com/MALIEV-Co-Ltd/Legacy.Maliev.NotificationService/actions/workflows/ci-main.yml)

Temporary .NET 11 compatibility service extracted from `maliev-web`. It preserves
the legacy `Maliev.EmailService` `/Emails` route contract while the new MALIEV
notification stack is developed independently.

Trusted migrated services use the JSON endpoint instead of the legacy query-string routes, keeping recipient addresses, subjects, and message bodies out of URLs and access logs.

## Architecture

`Api` calls `Application`. Provider-independent rules live in `Domain`, and the
Brevo provider adapter lives in `Data`. The API and image builds use
`Legacy.Maliev.ServiceDefaults` and `Legacy.Maliev.CompatibilityContracts`.
The full solution also compiles Accounting and Intranet consumers for compatibility tests.

The legacy routes need no database. The optional v2 delivery-intent store uses PostgreSQL
and is disabled by default. When enabled, startup checks that the schema is ready. The
service does not create or migrate it. The Accounting service needs live authorization
for each intent operation. Each intent permits a single provider submission attempt.
Provider acceptance does not establish delivery.

Keep provider credentials in runtime configuration. The Brevo API key must come from
`maliev-legacy-secrets` or an equivalent environment binding.

## API endpoints

Both the legacy and v1 send routes require authentication and the permission shown below.

| Purpose | Method | Route | Access |
| --- | --- | --- | --- |
| Info HTML email | `POST` | `/Emails/info` | `legacy.notifications.send` permission |
| Manufacturing HTML email | `POST` | `/Emails/manufacturing` | `legacy.notifications.send` permission |
| No-reply HTML email | `POST` | `/Emails/noreply` | `legacy.notifications.send` permission |
| Support HTML email | `POST` | `/Emails/support` | `legacy.notifications.send` permission |
| Info plaintext email | `POST` | `/Emails/info-plaintext` | `legacy.notifications.send` permission |
| Manufacturing plaintext email | `POST` | `/Emails/manufacturing-plaintext` | `legacy.notifications.send` permission |
| No-reply plaintext email | `POST` | `/Emails/noreply-plaintext` | `legacy.notifications.send` permission |
| Support plaintext email | `POST` | `/Emails/support-plaintext` | `legacy.notifications.send` permission |
| Transactional JSON email | `POST` | `/notifications/v1/email/{channel}` | `legacy.notifications.send` permission |
| Scalar UI | `GET` | `/emails/scalar` | Anonymous outside Production |

## Runtime boundaries

- Legacy route prefix: `/Emails`
- Scalar: `/emails/scalar` outside Production only
- Provider: Brevo transactional email
- Legacy and v1 defaults: stable idempotency key, 10-second attempt timeout and up to two retries for transient faults
- Database: optional configured PostgreSQL store for default-off delivery intents
- Secrets: `Brevo:ApiKey` from `maliev-legacy-secrets`
- Preserved request fields: `to`, `subject`, `body`, `replyTo`, `cc`, `bcc`, `files`
- Legacy combined attachment limit: 100 MiB
- Kestrel request-body limit: 100 MiB, including encoding and multipart overhead
- JSON request fields: `to`, `subject`, `body`, `replyTo`, `cc`, `bcc`, `attachments`
- The v1 controller checks a 200 MiB decoded attachment total. The lower Kestrel limit applies to the whole encoded request first.

Provider diagnostics record only the channel, provider status/failure type, attempt count,
and duration. Recipient addresses, subjects, bodies, attachments, and API keys are never
written to application logs. The legacy and v1 provider caps `Retry-After` at five seconds by
default. Caller cancellation stops retries.

The [canonical projection](docs/canonical-service-projection.md) checks the dormant
Service definition on PRs and main using a pinned, read-only GitOps checkout. It does
not apply resources or query a live cluster.

[Image publication](.github/workflows/publish-image.yml) is manual. It requires successful
validation, explicit confirmation and `LEGACY_DEPLOY_ENABLED` set to `true`. The publisher
requires protected `main` and uses OpenID Connect with the approved
`LEGACY_WORKLOAD_IDENTITY_PROVIDER` and `LEGACY_NOTIFICATION_PUBLISHER_SERVICE_ACCOUNT`.
It scans the image before publishing the commit tag and records the immutable digest.
Publication does not update GitOps or deploy the image.

## Validate

Use .NET SDK `11.0.101` to match [ordinary CI](.github/workflows/_build-and-test.yml).
CI builds and tests the solution in Release and checks each of the four production
assemblies for at least 80% line coverage.
By default, `MalievWorkspaceRoot` points to the parent directory. Use the workflow's
pinned sibling revisions for ServiceDefaults, CompatibilityContracts, AccountingService
and Intranet. Building the Accounting test project also prepares its pinned Auth proof.
The full suite requires Docker for disposable PostgreSQL fixtures. Use isolated synthetic
data and controlled transports.

The separate `acceptance/EmployeeRecoveryJoined` project and its two lock files remain
on .NET 10. Its direct reference to the .NET 11 API requires a separately reviewed
update. The commands below cover the service solution only.

```powershell
dotnet restore
dotnet build --configuration Release --no-restore
dotnet test --configuration Release --no-build --no-restore
dotnet format Legacy.Maliev.NotificationService.slnx --verify-no-changes --no-restore
dotnet list package --vulnerable --include-transitive
```
