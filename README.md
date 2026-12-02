# Legacy.Maliev.NotificationService

[![PR validation](https://github.com/MALIEV-Co-Ltd/Legacy.Maliev.NotificationService/actions/workflows/pr-validation.yml/badge.svg)](https://github.com/MALIEV-Co-Ltd/Legacy.Maliev.NotificationService/actions/workflows/pr-validation.yml)
[![Main CI](https://github.com/MALIEV-Co-Ltd/Legacy.Maliev.NotificationService/actions/workflows/ci-main.yml/badge.svg)](https://github.com/MALIEV-Co-Ltd/Legacy.Maliev.NotificationService/actions/workflows/ci-main.yml)

Temporary .NET 11 compatibility service extracted from `maliev-web`. It preserves
the legacy `Maliev.EmailService` `/Emails` route contract while the new MALIEV
notification stack is developed independently.

Trusted migrated services use the JSON endpoint instead of the legacy query-string routes, keeping recipient addresses, subjects, and message bodies out of URLs and access logs.

## Architecture

The service uses clean dependency direction: `Api` calls `Application`, provider-independent
domain rules live in `Domain`, and the Brevo provider adapter lives in `Data`. The service uses
the public `Legacy.Maliev.ServiceDefaults` and `Legacy.Maliev.CompatibilityContracts` repositories.
CI also checks out consumer repositories for compatibility validation. Compatibility namespaces
and email route/payload behavior remain unchanged.

The legacy service did not own a database. The optional, default-off delivery-intent feature
uses a configured PostgreSQL store and requires its schema to be ready; the service does not
provision or apply that schema. Provider credentials remain in runtime configuration only.
The Brevo API key must come from `maliev-legacy-secrets` or equivalent environment binding,
not from source.

## API endpoints

| Purpose | Method | Route | Access |
| --- | --- | --- | --- |
| Info HTML email | `POST` | `/Emails/info` | Authenticated |
| Manufacturing HTML email | `POST` | `/Emails/manufacturing` | Authenticated |
| No-reply HTML email | `POST` | `/Emails/noreply` | Authenticated |
| Support HTML email | `POST` | `/Emails/support` | Authenticated |
| Info plaintext email | `POST` | `/Emails/info-plaintext` | Authenticated |
| Manufacturing plaintext email | `POST` | `/Emails/manufacturing-plaintext` | Authenticated |
| No-reply plaintext email | `POST` | `/Emails/noreply-plaintext` | Authenticated |
| Support plaintext email | `POST` | `/Emails/support-plaintext` | Authenticated |
| Transactional JSON email | `POST` | `/notifications/v1/email/{channel}` | `legacy.notifications.send` permission |
| Scalar UI | `GET` | `/emails/scalar` | Anonymous |

## Runtime boundaries

- Legacy route prefix: `/Emails`
- Scalar: `/emails/scalar`
- Provider: Brevo transactional email
- Delivery resilience: stable idempotency key, 10-second attempt timeout, and at most two retries for network faults, HTTP 408/429, or provider 5xx responses
- Database: optional configured PostgreSQL store for default-off delivery intents
- Secrets: `Brevo:ApiKey` from `maliev-legacy-secrets`
- Preserved request fields: `to`, `subject`, `body`, `replyTo`, `cc`, `bcc`, `files`
- Legacy combined attachment limit: 100 MiB
- Kestrel request-body limit: 100 MiB, including encoding and multipart overhead
- Modern JSON request fields: `to`, `subject`, `body`, `replyTo`, `cc`, `bcc`, `attachments`; the controller checks a 200 MiB decoded aggregate attachment limit, subject to the lower Kestrel request-body limit

Provider diagnostics record only the channel, provider status/failure type, attempt count,
and duration. Recipient addresses, subjects, bodies, attachments, and API keys are never
written to application logs. Brevo `Retry-After` is honored up to the configured five-second
cap, and caller cancellation stops delivery without another attempt.

The dormant `maliev-gitops/3-apps/_legacy-notification-service` path exists separately from the
new implementation and remains absent from the enabled legacy environment. Its image tag stays
`not-published` until owner review is complete.

Image publication is manual-only through `publish-image.yml`. It first runs the complete validation
workflow, requires the `confirm-publication` boolean, builds with pinned public
`Legacy.Maliev.ServiceDefaults` and `Legacy.Maliev.CompatibilityContracts` commits, scans before
publication, and uses OpenID Connect rather than a stored Google service-account key. The repository
variables `LEGACY_GCP_WORKLOAD_IDENTITY_PROVIDER` and
`LEGACY_GCP_ARTIFACT_REGISTRY_SERVICE_ACCOUNT` must reference the approved existing identity before
the workflow can succeed. The workflow publishes only an immutable commit tag; it does not update
GitOps, apply Kubernetes resources, enable the dormant overlay, or deploy to GKE.

## Validate

Local validation requires the .NET 11 SDK. The build-and-test workflow passes SDK version
`11.0.100` to the shared validation action.

```powershell
dotnet restore
dotnet build --no-restore
dotnet test --no-build
dotnet format Legacy.Maliev.NotificationService.slnx --verify-no-changes --no-restore
dotnet list package --vulnerable --include-transitive
```
