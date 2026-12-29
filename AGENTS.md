# Legacy.Maliev.NotificationService

This repository is the public, sanitized legacy compatibility service for the
email notification endpoints that used to live in `R:\maliev-web` as `Maliev.EmailService`.

## Non-negotiable boundaries

- Keep the original `maliev-web` repository private.
- Do not copy monorepo Git history or legacy configuration/resource files.
- Do not commit Brevo API keys, connection strings, service-account material,
  JWT keys, SMTP credentials, or generated secret-audit evidence.
- Preserve the legacy `/Emails` route prefix and query/form field names until
  consumers are explicitly migrated.
- Keep the legacy routes database-free. Only the audited v2 delivery-intent
  store uses PostgreSQL. Keep it disabled by default. Do not provision or
  migrate its schema at startup or add storage without a separate audit.

## Validation

Use SDK `11.0.101` and the [validation prerequisites](README.md#validate).
Run from this repository root:

```powershell
dotnet restore
dotnet build --configuration Release --no-restore
dotnet test --configuration Release --no-build --no-restore
dotnet format Legacy.Maliev.NotificationService.slnx --verify-no-changes --no-restore
dotnet list package --vulnerable --include-transitive
gitleaks git . --redact=100 --exit-code 0 --no-banner --no-color
```

Inspect the redacted scan output. The report-only exit code does not prove a clean scan.

## Service conventions

- Runtime: .NET 11.
- OpenAPI UI: Use Scalar through `Legacy.Maliev.ServiceDefaults` outside Production only. Retain the compatibility namespace and keep Swashbuckle out.
- Logging: built-in `ILogger<T>` only; do not reintroduce `Maliev.LoggerService`.
- Auth: legacy `/Emails/*` endpoints require authentication and `legacy.notifications.send`.
- Provider: Brevo transactional email through typed options.
- Secrets: runtime-only `Brevo:ApiKey`, sourced from `maliev-legacy-secrets`.
