using System.Diagnostics.Metrics;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Legacy.Maliev.NotificationService.Data;
using Legacy.Maliev.NotificationService.Domain;
using Legacy.Maliev.NotificationService.Api.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.TestHost;
using Microsoft.IdentityModel.Tokens;
using OpenTelemetry.Metrics;

namespace Legacy.Maliev.NotificationService.Tests.Controllers;

// Actual normal Program and forwarding/HSTS/CORS/auth with a controlled HTTP provider.
// TestServer controls transport metadata; these are not live ingress/TLS proofs.
public sealed class NotificationHostTransportHttpTests
{
    private const string Proxy = "192.0.2.40";
    private const string Caller = "198.51.100.90";
    private const string ApiPath = "/Emails/info";

    [Theory]
    [InlineData("/emails/liveness", false, 200)]
    [InlineData("/emails/readiness", false, 200)]
    [InlineData(ApiPath, true, 200)]
    public async Task InternalHttp_PreservesProbeAndRealBearerAdmission(string path, bool bearer, int status)
    {
        await using var factory = Factory();
        var context = await SendAsync(factory, path, Caller, bearer: bearer);
        Assert.Equal(status, context.Response.StatusCode);
        Assert.Equal(path == ApiPath ? 1 : 0, factory.ProviderCalls);
        Assert.Equal(0, context.Response.Headers["Strict-Transport-Security"].Count);
        Assert.Equal(0, context.Response.Headers.Location.Count);
    }

    [Theory]
    [InlineData("Production", true)]
    [InlineData("Development", false)]
    public async Task DirectHttps_UsesProductionHstsWithoutRedirect(string environment, bool hsts)
    {
        await using var factory = Factory(environment: environment);
        var context = await SendAsync(factory, ApiPath, Caller, scheme: "https", bearer: true);
        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal(hsts ? "max-age=2592000" : "", context.Response.Headers["Strict-Transport-Security"].ToString());
        Assert.Equal(0, context.Response.Headers.Location.Count);
    }

    [Theory]
    [InlineData(Proxy)]
    [InlineData("::ffff:192.0.2.40")]
    public async Task TrustedEdgeHttps_UsesActualForwarderAndRealBearerAdmission(string remote)
    {
        await using var factory = Factory();
        var context = await SendAsync(factory, ApiPath, remote, forwardedScheme: "https", bearer: true);
        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("https", context.Request.Scheme);
        Assert.Equal(IPAddress.Parse(Caller), context.Connection.RemoteIpAddress);
        Assert.Equal("max-age=2592000", context.Response.Headers["Strict-Transport-Security"].ToString());
        Assert.Equal(0, context.Request.Headers["X-Notification-Original-Scheme"].Count);
    }

    [Theory]
    [InlineData("http")]
    [InlineData(null)]
    [InlineData("not a scheme")]
    [InlineData("https,http")]
    public async Task TrustedEdge_InsecureOrUnprovenSchemeRejectsBeforeAuthentication(string? forwardedScheme)
    {
        await using var factory = Factory();
        var context = await SendAsync(factory, ApiPath, Proxy, forwardedScheme: forwardedScheme);
        Assert.Equal(426, context.Response.StatusCode);
        Assert.Equal(0, factory.ProviderCalls);
        Assert.Equal(0, context.Response.Headers.WWWAuthenticate.Count);
        Assert.Equal(0, context.Response.Headers.Location.Count);
        Assert.Equal("application/problem+json", context.Response.ContentType);
    }

    [Theory]
    [InlineData(false, 401)]
    [InlineData(true, 403)]
    public async Task TrustedEdgeHttps_PreservesAnonymousAndWrongGrantDenial(bool signedWrongGrant, int status)
    {
        await using var factory = Factory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var context = await factory.Server.SendAsync(context =>
        {
            ConfigureRequest(context, ApiPath, Proxy, "http", "https", false, factory);
            if (signedWrongGrant) context.Request.Headers.Authorization = "Bearer " + factory.Token(includePermission: false);
        }, deadline.Token);
        Assert.Equal(status, context.Response.StatusCode);
        Assert.Equal("https", context.Request.Scheme);
        Assert.Equal("max-age=2592000", context.Response.Headers["Strict-Transport-Security"].ToString());
        Assert.Equal(0, context.Response.Headers.Location.Count);
        Assert.Equal(0, factory.ProviderCalls);
    }

    [Theory]
    [InlineData(Caller, true)]
    [InlineData(Proxy, false)]
    [InlineData(null, true)]
    public async Task UntrustedOrUnconfiguredPeer_CannotSpoofForwardedHttpsOrOriginalMarker(string? remote, bool configuredProxy)
    {
        await using var factory = Factory(configuredProxy: configuredProxy);
        var context = await SendAsync(factory, ApiPath, remote, forwardedScheme: "https", bearer: true, spoofOriginal: true);
        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("http", context.Request.Scheme);
        Assert.Equal(remote is null ? null : IPAddress.Parse(remote), context.Connection.RemoteIpAddress);
        Assert.Equal(0, context.Response.Headers["Strict-Transport-Security"].Count);
        Assert.Equal(0, context.Response.Headers.Location.Count);
        Assert.Equal(0, context.Request.Headers["X-Notification-Original-Scheme"].Count);
        Assert.Equal(0, context.Request.Headers["X-Original-Proto"].Count);
        if (!configuredProxy)
        {
            var options = factory.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;
            Assert.Empty(options.KnownProxies);
            Assert.Empty(options.KnownIPNetworks);
            Assert.Equal(ForwardedHeaders.None, options.ForwardedHeaders);
        }
    }

    [Theory]
    [InlineData("/emails/liveness")]
    [InlineData("/emails/readiness")]
    [InlineData("/emails/aspire-liveness")]
    public async Task RegisteredProbes_RemainReachableThroughTrustedHttp(string path)
    {
        await using var factory = Factory();
        var context = await SendAsync(factory, path, Proxy, forwardedScheme: "http");
        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal(0, context.Response.Headers.Location.Count);
        Assert.Equal(0, context.Response.Headers["Strict-Transport-Security"].Count);
    }

    [Theory]
    [InlineData("https://allowed.example.invalid", true)]
    [InlineData("https://unlisted.example.invalid", false)]
    public async Task ExplicitCorsPreflight_CompletesBeforeAuthenticationAtTrustedHttpsEdge(string origin, bool allowed)
    {
        await using var factory = Factory();
        var context = await factory.Server.SendAsync(context =>
        {
            ConfigureRequest(context, ApiPath, Proxy, "http", "https", false, factory);
            context.Request.Method = "OPTIONS";
            context.Request.Headers.Origin = origin;
            context.Request.Headers["Access-Control-Request-Method"] = "POST";
            context.Request.Headers["Access-Control-Request-Headers"] = "authorization,content-type";
        });
        Assert.Equal(204, context.Response.StatusCode);
        Assert.Equal(allowed ? origin : "", context.Response.Headers.AccessControlAllowOrigin.ToString());
        Assert.Equal(0, context.Response.Headers.WWWAuthenticate.Count);
        Assert.Equal("max-age=2592000", context.Response.Headers["Strict-Transport-Security"].ToString());
    }

    /// <summary>Requires numeric samples from the real metrics route without invoking the email provider.</summary>
    /// <returns>A task that completes when the scrape has the recorded counter, gauge and histogram.</returns>
    [Fact]
    public async Task EmailsMetrics_ReturnsNumericSamplesWithoutProviderCalls()
    {
        var prefix = $"notification_{Guid.NewGuid():N}";
        using var meter = new Meter(prefix);
        await using var factory = Factory();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.ConfigureOpenTelemetryMeterProvider(metrics => metrics.AddMeter(meter.Name))));
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        meter.CreateCounter<long>($"{prefix}_messages").Add(7);
        meter.CreateGauge<double>($"{prefix}_ratio").Record(2.75);
        meter.CreateHistogram<double>($"{prefix}_duration").Record(0.375);

        client.DefaultRequestHeaders.Accept.ParseAdd("text/plain; version=0.0.4");
        using var response = await client.GetAsync("/emails/metrics", deadline.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, factory.ProviderCalls);
        var text = await response.Content.ReadAsStringAsync(deadline.Token);
        var lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.NotEmpty(lines);
        AssertSample($"{prefix}_messages_total", 7);
        AssertSample($"{prefix}_ratio", 2.75);
        AssertSample($"{prefix}_duration_count", 1);
        AssertSample($"{prefix}_duration_sum", 0.375);

        void AssertSample(string name, double expected)
        {
            var line = Assert.Single(lines, row => row.StartsWith(name + " ", StringComparison.Ordinal)
                || row.StartsWith(name + "{", StringComparison.Ordinal));
            // Optional scope labels precede the value and an optional timestamp follows it.
            var start = line[name.Length] == '{' ? line.IndexOf('}') + 1 : name.Length;
            var value = line[start..].TrimStart().Split(' ', 2)[0];
            Assert.Equal(expected, double.Parse(value, CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    public async Task UnsupportedTransportPolicy_FailsNormalStartup()
    {
        await using var factory = Factory(policy: "trust-everything");
        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }

    [Fact]
    public async Task RegisteredHealth_IdentifiesOnlyTheServingHostWithoutSuccessfulProbeLogs()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var factory = Factory(observe: true);
        using var client = factory.CreateClient();
        var before = factory.Observation.Snapshot().Length;
        string? instance = null;
        foreach (var path in new[] { "/emails/liveness", "/emails/readiness", "/emails/liveness" })
        {
            using var response = await client.GetAsync(path, deadline.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var current = Assert.Single(response.Headers.GetValues("X-Maliev-Health-Instance"));
            Assert.True(Guid.TryParseExact(current, "N", out _));
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            instance ??= current;
            Assert.Equal(instance, current);
        }
        await using var other = Factory(observe: true);
        using var otherClient = other.CreateClient();
        using var independent = await otherClient.GetAsync("/emails/liveness", deadline.Token);
        Assert.NotEqual(instance, Assert.Single(independent.Headers.GetValues("X-Maliev-Health-Instance")));
        foreach (var path in new[] { "/emails/aspire-liveness", "/not-a-health-endpoint" })
        {
            using var response = await client.GetAsync(path, deadline.Token);
            Assert.False(response.Headers.Contains("X-Maliev-Health-Instance"));
        }
        using var post = await client.PostAsync("/emails/liveness", null, deadline.Token);
        Assert.False(post.Headers.Contains("X-Maliev-Health-Instance"));
        Assert.Equal(before, factory.Observation.Snapshot().Length);
        Assert.False(factory.Observation.Overflowed);
        Assert.Equal(0, factory.ProviderCalls);
        Assert.Equal(0, other.ProviderCalls);
    }

    [Fact]
    public async Task SyntheticObservation_RequiresNativeLoopbackAndNonceAndSharesTheHealthIdentity()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var factory = Factory(observe: true);
        using var client = factory.CreateClient();
        using var health = await client.GetAsync("/emails/liveness", deadline.Token);
        var instance = Assert.Single(health.Headers.GetValues("X-Maliev-Health-Instance"));
        const string diagnosticPath = "/internal/diagnostics/observability";
        const string nonce = "0123456789abcdef0123456789abcdef";
        foreach (var denied in new[]
        {
            (Remote: Caller, Nonce: nonce, Method: "GET"),
            (Remote: "127.0.0.1", Nonce: "invalid", Method: "GET"),
            (Remote: "127.0.0.1", Nonce: nonce, Method: "POST"),
        })
        {
            var response = await factory.Server.SendAsync(context =>
            {
                ConfigureRequest(context, diagnosticPath, denied.Remote, "http", null, false, factory);
                context.Request.Method = denied.Method;
                context.Request.Headers["X-Maliev-Diagnostic-Id"] = denied.Nonce;
                context.Request.Headers["X-Forwarded-For"] = "127.0.0.1";
            }, deadline.Token);
            Assert.Equal(404, response.Response.StatusCode);
            Assert.False(response.Response.Headers.ContainsKey("X-Maliev-Health-Instance"));
        }
        Assert.Empty(factory.Observation.Snapshot());
        var admitted = await factory.Server.SendAsync(context =>
        {
            ConfigureRequest(context, diagnosticPath, "127.0.0.1", "http", null, false, factory);
            context.Request.Headers["X-Maliev-Diagnostic-Id"] = nonce;
        }, deadline.Token);
        Assert.Equal(500, admitted.Response.StatusCode);
        Assert.Equal(instance, admitted.Response.Headers["X-Maliev-Health-Instance"].ToString());
        Assert.Equal(nonce, admitted.Response.Headers["X-Maliev-Diagnostic-Id"].ToString());
        Assert.Equal("no-store", admitted.Response.Headers.CacheControl.ToString());
        Assert.Equal("noindex", admitted.Response.Headers["X-Robots-Tag"].ToString());
        Assert.Equal(new[] { LogLevel.Warning, LogLevel.Error, LogLevel.Critical },
            factory.Observation.Snapshot());
        var throttled = await factory.Server.SendAsync(context =>
        {
            ConfigureRequest(context, diagnosticPath, "127.0.0.1", "http", null, false, factory);
            context.Request.Headers["X-Maliev-Diagnostic-Id"] = nonce;
        }, deadline.Token);
        Assert.Equal(429, throttled.Response.StatusCode);
        Assert.False(throttled.Response.Headers.ContainsKey("X-Maliev-Health-Instance"));
        Assert.Equal(new[] { LogLevel.Warning, LogLevel.Error, LogLevel.Critical },
            factory.Observation.Snapshot());
        Assert.False(factory.Observation.Overflowed);
        Assert.Equal(0, factory.ProviderCalls);
    }

    [Fact]
    public async Task OrdinaryProviderFailure_RecordsOneHandledFailureWithoutHealthOrSyntheticIdentity()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var factory = Factory(providerFailure: true, observe: true);
        var response = await factory.Server.SendAsync(context =>
            ConfigureRequest(context, ApiPath, Caller, "http", null, true, factory), deadline.Token);
        // SendAsync can expose headers before the completed-response observer returns.
        await response.Response.Body.CopyToAsync(Stream.Null, deadline.Token);
        Assert.Equal(502, response.Response.StatusCode);
        Assert.False(response.Response.Headers.ContainsKey("X-Maliev-Health-Instance"));
        Assert.False(response.Response.Headers.ContainsKey("X-Maliev-Diagnostic-Id"));
        Assert.Equal(new[] { LogLevel.Error }, factory.Observation.Snapshot());
        Assert.False(factory.Observation.Overflowed);
        Assert.Equal(1, factory.ProviderCalls);
    }

    private NotificationHostFactory Factory(bool configuredProxy = true, string environment = "Production",
        string policy = "InternalHttpWithTrustedEdgeHttps", bool providerFailure = false, bool observe = false) => new(configuredProxy, environment, policy, providerFailure, observe);

    private static Task<HttpContext> SendAsync(NotificationHostFactory factory, string path, string? remote,
        string scheme = "http", string? forwardedScheme = null, bool bearer = false, bool spoofOriginal = false) =>
        factory.Server.SendAsync(context =>
        {
            ConfigureRequest(context, path, remote, scheme, forwardedScheme, bearer, factory);
            if (spoofOriginal)
            {
                context.Request.Headers["X-Notification-Original-Scheme"] = "http";
                context.Request.Headers["X-Original-Proto"] = "https";
            }
        });

    private static void ConfigureRequest(HttpContext context, string path, string? remote, string scheme,
        string? forwardedScheme, bool bearer, NotificationHostFactory factory)
    {
        context.Connection.RemoteIpAddress = remote is null ? null : IPAddress.Parse(remote);
        context.Request.Method = path == ApiPath ? "POST" : "GET";
        context.Request.ContentType = "application/x-www-form-urlencoded";
        context.Request.ContentLength = 0;
        context.Request.Scheme = scheme;
        context.Request.Host = new HostString("notification.example.invalid");
        context.Request.Path = path;
        if (path == ApiPath) context.Request.QueryString = new QueryString("?to=recipient@example.invalid&subject=transport&body=controlled");
        if (forwardedScheme is not null)
        {
            context.Request.Headers["X-Forwarded-Proto"] = forwardedScheme;
            context.Request.Headers["X-Forwarded-For"] = Caller;
        }
        if (bearer) context.Request.Headers.Authorization = "Bearer " + factory.Token();
    }

    private sealed class NotificationHostFactory(bool configuredProxy, string environment, string policy, bool providerFailure = false, bool observe = false)
        : WebApplicationFactory<NotificationProgram>
    {
        private const string Issuer = "https://notification-host-policy-fixture.invalid";
        private const string Audience = "notification-host-policy";
        private readonly RSA signingKey = RSA.Create(2048);
        public int ProviderCalls { get; private set; }
        public ObservationCapture Observation { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            if (observe) builder.ConfigureLogging(logging => logging.AddProvider(Observation));
            var settings = new Dictionary<string, string?>
            {
                ["Jwt:PublicKey"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(signingKey.ExportSubjectPublicKeyInfoPem())),
                ["Jwt:Issuer"] = Issuer,
                ["Jwt:Audience"] = Audience,
                ["Cache:RedisEnabled"] = "false",
                ["CORS:AllowedOrigins:0"] = "https://allowed.example.invalid",
                ["ForwardedHeaders:KnownProxies:0"] = configuredProxy ? Proxy : "",
                ["NotificationHost:TransportPolicy"] = policy,
                ["Notifications:DeliveryIntentsEnabled"] = "false",
                ["Notifications:UseDevelopmentRecordingProvider"] = "false",
                ["Brevo:ApiKey"] = "synthetic-host-policy-only",
            };
            foreach (var channel in Enum.GetNames<EmailChannel>())
            {
                settings[$"Brevo:Senders:{channel}:Address"] = channel + "@example.invalid";
                settings[$"Brevo:Senders:{channel}:DisplayName"] = "Synthetic " + channel;
            }
            foreach (var setting in settings) builder.UseSetting(setting.Key, setting.Value);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(settings));
            builder.ConfigureServices(services => services.AddHttpClient<IBrevoNotificationTransport, BrevoNotificationTransport>()
                .ConfigurePrimaryHttpMessageHandler(() => new ControlledHandler(() => ProviderCalls++, providerFailure)));
        }

        public string Token(bool includePermission = true)
        {
            var now = DateTime.UtcNow;
            return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(Issuer, Audience,
                [new Claim(JwtRegisteredClaimNames.Sub, "notification-host-policy-fixture"), new Claim("permissions", includePermission ? NotificationPermissions.Send : "unrelated.fixture")],
                now.AddMinutes(-1), now.AddMinutes(5), new SigningCredentials(new RsaSecurityKey(signingKey), SecurityAlgorithms.RsaSha256)));
        }

        protected override Microsoft.Extensions.Hosting.IHost CreateHost(Microsoft.Extensions.Hosting.IHostBuilder builder)
        {
            var host = builder.Build();
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                host.StartAsync(timeout.Token).GetAwaiter().GetResult();
                return host;
            }
            catch
            {
                host.Dispose();
                throw;
            }
        }

        protected override void Dispose(bool disposing)
        {
            try { base.Dispose(disposing); }
            finally { if (disposing) signingKey.Dispose(); }
        }
    }

    // Passive bounded capture leaves the native console formatter, providers and filters unchanged.
    private sealed class ObservationCapture : ILoggerProvider
    {
        private readonly object gate = new();
        private readonly List<LogLevel> levels = [];
        public bool Overflowed { get; private set; }

        public LogLevel[] Snapshot()
        {
            lock (gate) return levels.ToArray();
        }

        public ILogger CreateLogger(string categoryName) => new CaptureLogger(this,
            categoryName is "Maliev.Aspire.ServiceDefaults.Diagnostics.PrivateRequestObservation"
                or "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware");
        public void Dispose() { }

        private sealed class CaptureLogger(ObservationCapture owner, bool selected) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => selected && logLevel >= LogLevel.Warning;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
                Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(logLevel)) return;
                lock (owner.gate)
                {
                    if (owner.levels.Count == 16) owner.Overflowed = true;
                    else owner.levels.Add(logLevel);
                }
            }
        }
    }

    private sealed class ControlledHandler(Action recordCall, bool failure = false) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            recordCall();
            if (failure) throw new InvalidOperationException("Synthetic controlled provider failure.");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"messageId\":\"synthetic-host-policy\"}", Encoding.UTF8, "application/json"),
            });
        }
    }
}
