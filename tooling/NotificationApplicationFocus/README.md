# Notification application focus

This optional, provider-free test project links the existing application-service
tests and the production application and domain projects. It permits a narrow
check of notification validation and provider-interface behavior without the
Accounting and Intranet test fixtures.

Run with the .NET 11 SDK:

```sh
dotnet test tooling/NotificationApplicationFocus/NotificationApplicationFocus.csproj
```

This is an additive local check. It does not replace the ordinary test project,
the joined recovery proof, provider testing, or protected-main validation.
