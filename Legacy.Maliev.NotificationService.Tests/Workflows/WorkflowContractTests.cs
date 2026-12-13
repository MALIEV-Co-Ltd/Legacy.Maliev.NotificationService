using System.Text.RegularExpressions;

using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Legacy.Maliev.NotificationService.Tests.Workflows;

public sealed class WorkflowContractTests
{
    private static readonly string Workflow = File.ReadAllText(FindRepositoryFile(".github", "workflows", "_build-and-test.yml"));
    private static readonly string ApiProject = File.ReadAllText(
        FindRepositoryFile("Legacy.Maliev.NotificationService.Api", "Legacy.Maliev.NotificationService.Api.csproj"));

    private static void BuildAndTest_RejectsPreviousUploadArtifactPin()
    {
        foreach (var previous in new[]
        {
            "043fb46d1a93c77aae656e7c1c64a875d1fc6a0a",
            "ea165f8d65b6e75b540449e92b4886f43607fa02"
        })
        {
            var previousPin = Workflow.Replace("actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9", "actions/upload-artifact@" + previous, StringComparison.Ordinal);
            Assert.NotEqual(Workflow, previousPin);
            Assert.Throws<InvalidOperationException>(() => WorkflowContractValidator.Validate(previousPin));
        }
    }

    [Fact]
    public void BuildAndTest_SatisfiesStructuralContract()
    {
        BuildAndTest_RejectsPreviousUploadArtifactPin();
        WorkflowContractValidator.Validate(Workflow);

        // Keep these assertions in the frozen structural case: the attachment
        // proof independently verifies the complete 371-test evidence roster.
        const string sdk = "          dotnet-version: '11.0.101'\n";
        AssertMutationRejected(sdk, string.Empty);
        AssertMutationRejected(sdk, "          dotnet-version: '10.0.100'\n");
        AssertMutationRejected(sdk, "          dotnet-version: '11.0.x'\n");
        AssertMutationRejected("ref: " + WorkflowContractValidator.AccountingSourceRevision, "ref: c22e94a8202964a85ee69b96d5fe62cdc1fafe55");
        AssertMutationRejected("ref: 826d348795235130e0e79ea6b1f8cec90a3307cd", "ref: 7edcd961024868513fd5f373cab3dcb261197f77");
        AssertMutationRejected("ref: fd32d46523a7f39404f7776851ce33403fca5ce3", "ref: cda7e5f6817e9462f058eaf6638da58c27e75024");
        AssertMutationRejected("timeout-minutes: 45", "timeout-minutes: 450");
        AssertMutationRejected("fetch-depth: 0", "fetch-depth: 1");
        AssertMutationRejected("timeout-minutes: 20", "timeout-minutes: 200");
        AssertMutationRejected("python3 -B scripts/prove_attachment_name.py runner-results", "echo skipped causal proof");
        AssertMutationRejected("python3 -B -m unittest discover -s scripts -p test_prove_attachment_name.py", "echo skipped causal controls");
    }

    [Theory]
    [InlineData("ref: 7a449b36fe5f4f7b9e436d2c6063321480aa4a3f", "ref: main")]
    [InlineData("ref: 7a449b36fe5f4f7b9e436d2c6063321480aa4a3f", "ref: 73dd7304ffe85ec504389fd7664cc39070b9f148")]
    [InlineData("path: .dependencies/Legacy.Maliev.Workflows", "path: .dependencies/unreviewed-guard")]
    [InlineData("sparse-checkout-cone-mode: 'false'", "sparse-checkout-cone-mode: 'true'")]
    [InlineData("-RepositoryPath $env:GITHUB_WORKSPACE", "-RepositoryPath $PSScriptRoot")]
    [InlineData("timeout-minutes: 2\n        shell: pwsh", "timeout-minutes: 20\n        shell: pwsh")]
    public void BuildAndTest_RejectsChangedProviderGuardProducerOrCaller(string original, string replacement) =>
        AssertMutationRejected(original, replacement);

    [Fact]
    public void BuildAndTest_RejectsSharedActionMainWithPinnedShaComment()
    {
        AssertMutationRejected(
            "MALIEV-Co-Ltd/Legacy.Maliev.Workflows/actions/dotnet-validate@73dd7304ffe85ec504389fd7664cc39070b9f148",
            "MALIEV-Co-Ltd/Legacy.Maliev.Workflows/actions/dotnet-validate@main # 73dd7304ffe85ec504389fd7664cc39070b9f148");
    }

    [Fact]
    public void BuildAndTest_RejectsCommentedDependencySha()
    {
        AssertMutationRejected(
            "ref: 826d348795235130e0e79ea6b1f8cec90a3307cd",
            "ref: main # 826d348795235130e0e79ea6b1f8cec90a3307cd");
    }

    [Theory]
    [InlineData("ref: c22e94a8202964a85ee69b96d5fe62cdc1fafe55", "ref: main")]
    [InlineData("repository: MALIEV-Co-Ltd/Legacy.Maliev.AccountingService", "repository: MALIEV-Co-Ltd/Legacy.Maliev.OrderService")]
    [InlineData("path: .dependencies/Legacy.Maliev.AccountingService", "path: .dependencies/other-accounting")]
    public void BuildAndTest_RejectsChangedJoinedConsumer(string original, string replacement)
    {
        // Preserve the accepted case identity while testing the current reviewed producer.
        var needle = original == "ref: c22e94a8202964a85ee69b96d5fe62cdc1fafe55"
            ? "ref: " + WorkflowContractValidator.AccountingSourceRevision
            : original;
        AssertMutationRejected(needle, replacement);
    }

    [Theory]
    [InlineData("ref: cda7e5f6817e9462f058eaf6638da58c27e75024", "ref: main")]
    [InlineData("repository: MALIEV-Co-Ltd/Legacy.Maliev.Intranet", "repository: MALIEV-Co-Ltd/Legacy.Maliev.OrderService")]
    [InlineData("path: .dependencies/Legacy.Maliev.Intranet", "path: .dependencies/other-intranet")]
    [InlineData("python3 scripts/verify-order-notification-consumer.py .dependencies/Legacy.Maliev.Intranet", "echo skipped consumer verification")]
    public void BuildAndTest_RejectsChangedCurrentBffConsumerOrMissingPrecompileGuard(string original, string replacement)
    {
        // Preserve the accepted test identity while exercising the current exact consumer pin.
        var needle = original == "ref: cda7e5f6817e9462f058eaf6638da58c27e75024"
            ? "ref: fd32d46523a7f39404f7776851ce33403fca5ce3"
            : original;
        AssertMutationRejected(needle, replacement);
    }

    [Theory]
    [InlineData("VSTestCollect: XPlat Code Coverage", "VSTestCollect: disabled")]
    [InlineData("if: always()", "if: success()")]
    public void BuildAndTest_RejectsMissingRawEvidence(string original, string replacement) => AssertMutationRejected(original, replacement);

    [Theory]
    [InlineData("timeout-minutes: 6", "timeout-minutes: 60")]
    [InlineData("python3 scripts/preload-postgres-image.py", "python3 scripts/preload-postgres-image.py --image postgres:latest")]
    [InlineData("python3 -m unittest discover -s scripts -p test_preload_postgres_image.py -v", "echo skipped preload controls")]
    [InlineData("timeout-minutes: 6", "continue-on-error: true\n        timeout-minutes: 6")]
    public void BuildAndTest_RejectsChangedOrNonblockingImagePreload(string original, string replacement) => AssertMutationRejected(original, replacement);

    [Fact]
    public void ApiProject_UsesOnlyLegacyServiceDefaults()
    {
        Assert.Contains("Legacy.Maliev.ServiceDefaults", ApiProject, StringComparison.Ordinal);
        Assert.DoesNotContain("Maliev.Aspire\\Maliev.Aspire.ServiceDefaults", ApiProject, StringComparison.Ordinal);
        Assert.DoesNotContain("Include=\"Maliev.Aspire.ServiceDefaults\"", ApiProject, StringComparison.Ordinal);
    }

    [Fact]
    public void Source5ac_UsesVerifiedSharedLoggingInCiAndSelfContainedImageBuild()
    {
        const string defaultsSha = "826d348795235130e0e79ea6b1f8cec90a3307cd";
        const string compatibilitySha = "78e48ffc4ee000df0510cba5e7c7a3c4c4d539d7";
        var program = File.ReadAllText(FindRepositoryFile("Legacy.Maliev.NotificationService.Api", "Program.cs"));
        var dockerfile = File.ReadAllText(FindRepositoryFile("Legacy.Maliev.NotificationService.Api", "Dockerfile"));

        Assert.Contains($"ref: {defaultsSha}", Workflow, StringComparison.Ordinal);
        Assert.Contains($"checkout {defaultsSha}", dockerfile, StringComparison.Ordinal);
        Assert.Contains($"checkout {compatibilitySha}", dockerfile, StringComparison.Ordinal);
        Assert.Contains("-p:MalievWorkspaceRoot=/dependencies", dockerfile, StringComparison.Ordinal);
        Assert.DoesNotContain("COPY .dependencies/", dockerfile, StringComparison.Ordinal);
        Assert.Contains("builder.AddServiceDefaults()", program, StringComparison.Ordinal);
        Assert.Contains("app.UseStandardMiddleware()", program, StringComparison.Ordinal);
        Assert.DoesNotContain("NativeLogging", program, StringComparison.Ordinal);
        Assert.DoesNotContain("LoggerService", program, StringComparison.Ordinal);
        Assert.DoesNotContain("NativeLogging", ApiProject, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildAndTest_RejectsJobPermissionEscalation()
    {
        AssertMutationRejected(
            "  validate:\n    name: validate",
            "  validate:\n    permissions:\n      contents: write\n    name: validate");
    }

    [Fact]
    public void BuildAndTest_RejectsSecretReferenceAnywhere()
    {
        var mutated = $"{Workflow}\n# ${{{{ secrets.X }}}}\n";

        Assert.Throws<InvalidOperationException>(() => WorkflowContractValidator.Validate(mutated));
    }

    [Theory]
    [InlineData("${{secrets.X}}")]
    [InlineData("${{ secrets['X'] }}")]
    public void BuildAndTest_RejectsSecretExpressionInJobEnvironment(string expression)
    {
        AssertMutationRejected(
            "    env:\n      MalievWorkspaceRoot: ${{ github.workspace }}/.dependencies",
            $"    env:\n      MalievWorkspaceRoot: ${{{{ github.workspace }}}}/.dependencies\n      REVIEW_TOKEN: {expression}");
    }

    [Fact]
    public void BuildAndTest_RejectsWhitespaceObfuscatedRestoreCommand()
    {
        AssertMutationRejected(
            "          solution: Legacy.Maliev.NotificationService.slnx",
            "          solution: Legacy.Maliev.NotificationService.slnx\n      - run: dotnet  restore Legacy.Maliev.NotificationService.slnx");
    }

    [Fact]
    public void BuildAndTest_RejectsMissingLocalDependencyOptIn()
    {
        AssertMutationRejected(
            "          use-local-maliev-dependencies: 'true'\n",
            string.Empty);
    }

    [Fact]
    public void BuildAndTest_RejectsReservedGitHubActionsOverride()
    {
        AssertMutationRejected(
            "          use-local-maliev-dependencies: 'true'\n",
            "          use-local-maliev-dependencies: 'true'\n        env:\n          GITHUB_ACTIONS: 'false'\n");
    }

    [Fact]
    public void ImagePublication_IsManualValidatedOidcOnlyAndDoesNotDeploy()
    {
        var source = File.ReadAllText(FindRepositoryFile(".github", "workflows", "publish-image.yml"));

        Assert.Contains("workflow_dispatch:", source, StringComparison.Ordinal);
        Assert.Contains("confirm-publication:", source, StringComparison.Ordinal);
        Assert.Contains("type: boolean", source, StringComparison.Ordinal);
        Assert.Contains("default: false", source, StringComparison.Ordinal);
        Assert.Contains("validate:\n    uses: ./.github/workflows/_build-and-test.yml", Normalize(source), StringComparison.Ordinal);
        Assert.Contains("needs: validate", source, StringComparison.Ordinal);
        Assert.Contains("inputs.confirm-publication == true", source, StringComparison.Ordinal);
        Assert.Contains("vars.LEGACY_DEPLOY_ENABLED == 'true'", source, StringComparison.Ordinal);
        Assert.Contains("contents: read", source, StringComparison.Ordinal);
        Assert.Contains("id-token: write", source, StringComparison.Ordinal);
        Assert.Matches(
            @"MALIEV-Co-Ltd/Legacy\.Maliev\.Workflows/\.github/workflows/publish-image\.yml@[0-9a-f]{40}",
            source);
        Assert.Contains("image: ${{ vars.LEGACY_ARTIFACT_REGISTRY }}/legacy-maliev-notification-service", source, StringComparison.Ordinal);
        Assert.Contains("dockerfile: Legacy.Maliev.NotificationService.Api/Dockerfile", source, StringComparison.Ordinal);
        Assert.Contains("context: .", source, StringComparison.Ordinal);
        Assert.Contains("environment: legacy-production", source, StringComparison.Ordinal);
        Assert.Contains("workload-identity-provider: ${{ vars.LEGACY_WORKLOAD_IDENTITY_PROVIDER }}", source, StringComparison.Ordinal);
        Assert.Contains("service-account: ${{ vars.LEGACY_NOTIFICATION_PUBLISHER_SERVICE_ACCOUNT }}", source, StringComparison.Ordinal);
        Assert.DoesNotContain("legacy-service-defaults-ref:", source, StringComparison.Ordinal);
        Assert.DoesNotContain("compatibility-contracts-ref:", source, StringComparison.Ordinal);

        Assert.DoesNotContain("push:", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("pull_request", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("schedule:", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secrets.", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("credentials_json", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("kubectl", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("argocd", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("gitops", source, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertMutationRejected(string original, string replacement)
    {
        Assert.Contains(original, Workflow, StringComparison.Ordinal);
        var mutated = Workflow.Replace(original, replacement, StringComparison.Ordinal);

        Assert.Throws<InvalidOperationException>(() => WorkflowContractValidator.Validate(mutated));
    }

    private static string FindRepositoryFile(params string[] segments)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            var candidate = Path.Combine([directory.FullName, .. segments]);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not find repository file '{Path.Combine(segments)}'.");
    }

    private static string Normalize(string value) => value.Replace("\r\n", "\n", StringComparison.Ordinal);
}

internal static partial class WorkflowContractValidator
{
    internal const string AccountingSourceRevision = "3ec1aecd1ac10fc13c939aa773ba51166b462404";
    private const string CheckoutAction = "actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1";
    private const string SharedValidationAction = "MALIEV-Co-Ltd/Legacy.Maliev.Workflows/actions/dotnet-validate@73dd7304ffe85ec504389fd7664cc39070b9f148";
    private const string ProviderGuardRun = """
        $ErrorActionPreference = 'Stop'
        $tools = Join-Path $env:GITHUB_WORKSPACE '.dependencies/Legacy.Maliev.Workflows/scripts'
        foreach ($name in @('Invoke-JwtSigningResourceScan.ps1', 'JwtSigningResourceScanner.ps1')) {
            if (-not (Test-Path -LiteralPath (Join-Path $tools $name) -PathType Leaf)) {
                [Console]::Error.WriteLine('[jwt-resource-scan] FAILED: trusted scanner unavailable; details redacted')
                exit 1
            }
        }
        & (Join-Path $tools 'Invoke-JwtSigningResourceScan.ps1') -RepositoryPath $env:GITHUB_WORKSPACE
        """;

    public static void Validate(string workflow)
    {
        if (SecretExpression().IsMatch(workflow))
        {
            throw new InvalidOperationException("Workflow must not reference secrets.");
        }

        var yaml = new YamlStream();
        try
        {
            yaml.Load(new StringReader(workflow));
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException("Workflow must be valid YAML.", exception);
        }

        if (yaml.Documents.Count != 1 || yaml.Documents[0].RootNode is not YamlMappingNode root)
        {
            throw new InvalidOperationException("Workflow must contain exactly one mapping document.");
        }

        var workflowPermissions = RequireExactReadOnlyPermissions(RequireMapping(root, "permissions"), "workflow");
        var jobs = RequireMapping(root, "jobs");
        if (jobs.Children.Count != 1)
        {
            throw new InvalidOperationException("Workflow must define only the validate job.");
        }

        var validateJob = RequireMapping(jobs, "validate");
        var jobPermissionsNode = GetOptional(validateJob, "permissions");
        var effectiveJobPermissions = jobPermissionsNode is null
            ? workflowPermissions
            : RequireExactReadOnlyPermissions(RequireMapping(jobPermissionsNode, "jobs.validate.permissions"), "validate job");
        if (!effectiveJobPermissions.SequenceEqual(workflowPermissions, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Validate job permissions must not differ from workflow permissions.");
        }

        RequireScalarValue(validateJob, "name", "validate");
        RequireScalarValue(validateJob, "timeout-minutes", "45");
        RejectDuplicatedValidationActionsAndCommands(jobs);

        var steps = RequireSequence(validateJob, "steps");
        if (steps.Children.Count != 13)
        {
            throw new InvalidOperationException("Validate job must retain its eleven validation steps and exactly two pinned provider guard steps.");
        }

        var environment = RequireMapping(validateJob, "env");
        if (environment.Children.Count != 4)
        {
            throw new InvalidOperationException("Validate environment must contain only dependency root and evidence properties.");
        }

        RequireScalarValue(environment, "MalievWorkspaceRoot", "${{ github.workspace }}/.dependencies");
        RequireScalarValue(environment, "VSTestCollect", "XPlat Code Coverage");
        RequireScalarValue(environment, "VSTestLogger", "trx");
        RequireScalarValue(environment, "VSTestResultsDirectory", "${{ github.workspace }}/runner-results");

        var causal = RequireMapping(steps.Children[10], "causal proof");
        if (causal.Children.Count != 3)
        {
            throw new InvalidOperationException("Causal proof must contain only name, bounded timeout and exact run.");
        }

        RequireScalarValue(causal, "name", "Prove legacy attachment filename correction causally");
        RequireScalarValue(causal, "timeout-minutes", "20");
        RequireScalarValue(causal, "run", "python3 -B -m unittest discover -s scripts -p test_prove_attachment_name.py\npython3 -B scripts/prove_attachment_name.py runner-results");
        var gate = RequireMapping(steps.Children[11], "coverage gate");
        if (gate.Children.Count != 2)
        {
            throw new InvalidOperationException("Coverage gate must contain only name and run.");
        }

        RequireScalarValue(gate, "name", "Gate owned production coverage");
        RequireScalarValue(gate, "run", "python3 scripts/verify-runner-coverage.py runner-results");
        var evidence = RequireMapping(steps.Children[12], "evidence upload");
        if (evidence.Children.Count != 4)
        {
            throw new InvalidOperationException("Evidence upload must contain exactly name, if, uses and with.");
        }

        RequireScalarValue(evidence, "name", "Preserve validation evidence");
        RequireScalarValue(evidence, "if", "always()");
        RequireScalarValue(evidence, "uses", "actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9");
        var evidenceInputs = RequireMapping(evidence, "with");
        if (evidenceInputs.Children.Count != 4)
        {
            throw new InvalidOperationException("Evidence upload must have exactly four bounded inputs.");
        }

        RequireScalarValue(evidenceInputs, "name", "notification-validation-${{ github.sha }}");
        RequireScalarValue(evidenceInputs, "path", "runner-results");
        RequireScalarValue(evidenceInputs, "if-no-files-found", "warn");
        RequireScalarValue(evidenceInputs, "retention-days", "7");

        ValidateStep(
            steps.Children[0],
            CheckoutAction,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["fetch-depth"] = "0",
                ["persist-credentials"] = "false",
            });
        ValidateStep(
            steps.Children[1],
            CheckoutAction,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["repository"] = "MALIEV-Co-Ltd/Legacy.Maliev.ServiceDefaults",
                ["ref"] = "826d348795235130e0e79ea6b1f8cec90a3307cd",
                ["path"] = ".dependencies/Legacy.Maliev.ServiceDefaults",
                ["persist-credentials"] = "false",
            });
        ValidateStep(
            steps.Children[2],
            CheckoutAction,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["repository"] = "MALIEV-Co-Ltd/Legacy.Maliev.CompatibilityContracts",
                ["ref"] = "78e48ffc4ee000df0510cba5e7c7a3c4c4d539d7",
                ["path"] = ".dependencies/Legacy.Maliev.CompatibilityContracts",
                ["persist-credentials"] = "false",
            });
        ValidateStep(
            steps.Children[3],
            CheckoutAction,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["repository"] = "MALIEV-Co-Ltd/Legacy.Maliev.AccountingService",
                ["ref"] = AccountingSourceRevision,
                ["path"] = ".dependencies/Legacy.Maliev.AccountingService",
                ["persist-credentials"] = "false",
            });
        ValidateStep(
            steps.Children[4],
            CheckoutAction,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["repository"] = "MALIEV-Co-Ltd/Legacy.Maliev.Intranet",
                ["ref"] = "fd32d46523a7f39404f7776851ce33403fca5ce3",
                ["path"] = ".dependencies/Legacy.Maliev.Intranet",
                ["persist-credentials"] = "false",
            });
        var consumerVerification = RequireMapping(steps.Children[5], "consumer verification");
        if (consumerVerification.Children.Count != 2)
            throw new InvalidOperationException("Consumer verification must contain only name and run.");
        RequireScalarValue(consumerVerification, "name", "Verify exact BFF consumer before compilation");
        RequireScalarValue(consumerVerification, "run", "python3 scripts/verify-order-notification-consumer.py .dependencies/Legacy.Maliev.Intranet");
        var preload = RequireMapping(steps.Children[6], "image preload");
        if (preload.Children.Count != 3)
            throw new InvalidOperationException("Image preload must contain only name, bounded timeout and exact run.");
        RequireScalarValue(preload, "name", "Preload unchanged PostgreSQL test image");
        RequireScalarValue(preload, "timeout-minutes", "6");
        RequireScalarValue(preload, "run", "python3 -m unittest discover -s scripts -p test_preload_postgres_image.py -v\npython3 scripts/preload-postgres-image.py\n");
        ValidateStep(
            steps.Children[7],
            CheckoutAction,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["repository"] = "MALIEV-Co-Ltd/Legacy.Maliev.Workflows",
                ["ref"] = "7a449b36fe5f4f7b9e436d2c6063321480aa4a3f",
                ["path"] = ".dependencies/Legacy.Maliev.Workflows",
                ["persist-credentials"] = "false",
                ["sparse-checkout"] = "scripts/Invoke-JwtSigningResourceScan.ps1\nscripts/JwtSigningResourceScanner.ps1\n",
                ["sparse-checkout-cone-mode"] = "false",
            });
        var providerGuard = RequireMapping(steps.Children[8], "provider resource guard");
        if (providerGuard.Children.Count != 4)
            throw new InvalidOperationException("Provider guard must contain only name, bounded timeout, shell and exact run.");
        RequireScalarValue(providerGuard, "name", "Scan tracked JWT and provider resources");
        RequireScalarValue(providerGuard, "timeout-minutes", "2");
        RequireScalarValue(providerGuard, "shell", "pwsh");
        RequireScalarValue(providerGuard, "run", ProviderGuardRun);
        ValidateStep(
            steps.Children[9],
            SharedValidationAction,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["solution"] = "Legacy.Maliev.NotificationService.slnx",
                ["dotnet-version"] = "11.0.101",
                ["use-local-maliev-dependencies"] = "true",
            });
    }

    private static IReadOnlyList<string> RequireExactReadOnlyPermissions(YamlMappingNode permissions, string scope)
    {
        if (permissions.Children.Count != 1)
        {
            throw new InvalidOperationException($"{scope} permissions must contain only contents: read.");
        }

        RequireScalarValue(permissions, "contents", "read");
        return ["contents:read"];
    }

    private static void ValidateStep(
        YamlNode node,
        string expectedAction,
        IReadOnlyDictionary<string, string> expectedInputs)
    {
        var step = RequireMapping(node, "workflow step");
        var allowedKeys = new HashSet<string>(["name", "uses", "with"], StringComparer.Ordinal);

        var actualKeys = step.Children.Keys.Select(RequireScalar).ToHashSet(StringComparer.Ordinal);
        if (!actualKeys.SetEquals(allowedKeys))
        {
            throw new InvalidOperationException("Each workflow step must contain exactly name, uses, and with.");
        }

        var name = RequireScalar(GetRequired(step, "name"));
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("Workflow step name must not be empty.");
        }

        RequireScalarValue(step, "uses", expectedAction);
        var inputs = RequireMapping(step, "with");
        if (inputs.Children.Count != expectedInputs.Count)
        {
            throw new InvalidOperationException($"Action {expectedAction} has an unexpected input count.");
        }

        foreach (var expectedInput in expectedInputs)
        {
            RequireScalarValue(inputs, expectedInput.Key, expectedInput.Value);
        }

        var environment = GetOptional(step, "env");
        if (environment is not null)
        {
            throw new InvalidOperationException("Workflow action steps must not override reserved environment variables.");
        }

        if (expectedInputs.ContainsKey("use-local-maliev-dependencies"))
        {
            var useLocalDependencies = GetRequired(inputs, "use-local-maliev-dependencies") as YamlScalarNode;
            if (useLocalDependencies?.Style != ScalarStyle.SingleQuoted)
            {
                throw new InvalidOperationException("use-local-maliev-dependencies must use the single-quoted string value 'true'.");
            }
        }
    }

    private static void RejectDuplicatedValidationActionsAndCommands(YamlMappingNode jobs)
    {
        foreach (var jobNode in jobs.Children.Values.OfType<YamlMappingNode>())
        {
            var stepsNode = GetOptional(jobNode, "steps");
            if (stepsNode is not YamlSequenceNode steps)
            {
                continue;
            }

            foreach (var stepNode in steps.Children.OfType<YamlMappingNode>())
            {
                if (GetOptional(stepNode, "uses") is YamlScalarNode usesNode)
                {
                    var action = usesNode.Value ?? string.Empty;
                    if (action.StartsWith("actions/setup-dotnet@", StringComparison.OrdinalIgnoreCase)
                        || action.StartsWith("actions/cache@", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException($"Caller duplicates shared action {action}.");
                    }
                }

                if (GetOptional(stepNode, "run") is YamlScalarNode runNode)
                {
                    RejectDuplicatedDotNetCommand(runNode.Value ?? string.Empty);
                }
            }
        }
    }

    private static void RejectDuplicatedDotNetCommand(string command)
    {
        var tokens = command
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token => token.Trim('"', '\'', ';', '&', '|').ToLowerInvariant())
            .Where(token => token.Length > 0)
            .ToArray();

        for (var index = 0; index < tokens.Length - 1; index++)
        {
            if (!string.Equals(tokens[index], "dotnet", StringComparison.Ordinal))
            {
                continue;
            }

            var verb = tokens[index + 1];
            if (verb is "restore" or "build" or "test" or "format" or "list"
                || tokens[(index + 1)..].Any(token => token is "audit" or "--vulnerable"))
            {
                throw new InvalidOperationException($"Caller duplicates shared dotnet validation command: {verb}.");
            }
        }
    }

    private static YamlMappingNode RequireMapping(YamlMappingNode parent, string key) =>
        RequireMapping(GetRequired(parent, key), key);

    private static YamlMappingNode RequireMapping(YamlNode node, string description)
    {
        return node as YamlMappingNode
            ?? throw new InvalidOperationException($"{description} must be a mapping.");
    }

    private static YamlSequenceNode RequireSequence(YamlMappingNode parent, string key)
    {
        return GetRequired(parent, key) as YamlSequenceNode
            ?? throw new InvalidOperationException($"{key} must be a sequence.");
    }

    private static void RequireScalarValue(YamlMappingNode parent, string key, string expected)
    {
        var actual = RequireScalar(GetRequired(parent, key));
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{key} must equal '{expected}', but was '{actual}'.");
        }
    }

    private static string RequireScalar(YamlNode node)
    {
        return (node as YamlScalarNode)?.Value
            ?? throw new InvalidOperationException("Expected a scalar YAML value.");
    }

    private static YamlNode GetRequired(YamlMappingNode parent, string key)
    {
        return GetOptional(parent, key)
            ?? throw new InvalidOperationException($"Missing required YAML key '{key}'.");
    }

    private static YamlNode? GetOptional(YamlMappingNode parent, string key)
    {
        foreach (var child in parent.Children)
        {
            if (child.Key is YamlScalarNode scalar && string.Equals(scalar.Value, key, StringComparison.Ordinal))
            {
                return child.Value;
            }
        }

        return null;
    }

    [GeneratedRegex(@"\$\{\{\s*secrets\s*(?:\.|\[)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretExpression();
}
