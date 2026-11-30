using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NorthglassOnboarding.Application.Capabilities;
using NorthglassOnboarding.Application.Contractors;
using NorthglassOnboarding.Infrastructure;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// The model-callable surface: exactly five capabilities, each returning a
/// bounded snapshot
/// rather than an entity, and reachable by a model through function invocation.
/// </summary>
public class CapabilityContractTests
{
    private static readonly string[] TheFiveCapabilities =
    [
        CapabilityNames.GetEngagementRequirements,
        CapabilityNames.FindExistingContractor,
        CapabilityNames.AnalyzeSupportingDocument,
        CapabilityNames.RecordAnalysisProposal,
        CapabilityNames.RequestHumanReview
    ];

    [Theory]
    [InlineData(
        CapabilityNames.GetEngagementRequirements,
        "allowedRole,engagementEndDate,engagementOwner,maximumRate"
    )]
    [InlineData(
        CapabilityNames.FindExistingContractor,
        "alreadyRegistered,matches"
    )]
    [InlineData(
        CapabilityNames.AnalyzeSupportingDocument,
        "documentType,proposedValues"
    )]
    [InlineData(
        CapabilityNames.RecordAnalysisProposal,
        "documentType,field,value"
    )]
    [InlineData(
        CapabilityNames.RequestHumanReview,
        "outcome,requestedAt"
    )]
    public async Task EachCapability_ReturnsOnlyItsBoundedFields(string capability,
        string expectedFields)
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest());

        await using var context = harness.CreateContext();
        var registry = harness.CreateCapabilityRegistry(context,
            TestCallerContext.OperationsReviewer);

        var result = CapabilityCalls.Parse(await registry.InvokeAsync(capability,
            CapabilityCalls.Arguments(caseId)));

        Assert.Equal("Completed",
            result.GetProperty("outcome").GetString());
        Assert.Equal(["outcome", "value"],
            CapabilityCalls.PropertyNames(result));
        Assert.Equal(expectedFields.Split(','),
            CapabilityCalls.PropertyNames(result.GetProperty("value")));
    }

    [Fact]
    public async Task
        GetEngagementRequirements_ReturnsTheFourPermittedFields_AndNotTheEngagementRecord()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest());

        await using var context = harness.CreateContext();
        var registry = harness.CreateCapabilityRegistry(context,
            TestCallerContext.OperationsReviewer);

        var json = await registry.InvokeAsync(CapabilityNames.GetEngagementRequirements,
            CapabilityCalls.Arguments(caseId));
        var requirements = CapabilityCalls.Parse(json).GetProperty("value");

        Assert.Equal("Senior .NET Engineer",
            requirements.GetProperty("allowedRole").GetString());
        Assert.Equal(900m,
            requirements.GetProperty("maximumRate").GetDecimal());
        Assert.Equal("2027-03-31",
            requirements.GetProperty("engagementEndDate").GetString());
        Assert.Equal("Priya Raman",
            requirements.GetProperty("engagementOwner").GetString());

        // The rest of the engagement record never reaches the model.
        Assert.DoesNotContain("Halden Rail",
            json,
            StringComparison.Ordinal);
        Assert.DoesNotContain("ENG-4471",
            json,
            StringComparison.Ordinal);
        Assert.DoesNotContain("clientName",
            json,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("engagementId",
            json,
            StringComparison.OrdinalIgnoreCase);

        // And the contract cannot quietly grow: the snapshot type has exactly
        // four members.
        Assert.Equal(["AllowedRole", "EngagementEndDate", "EngagementOwner",
                "MaximumRate"],
            typeof(EngagementRequirements).GetProperties().Select(property => property.Name)
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task
        FindExistingContractor_FindsTheSeededDuplicate_AndReturnsABoundedMatch()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests
            .AlreadyRegisteredSubcontractorRequest());

        await using var context = harness.CreateContext();
        var registry = harness.CreateCapabilityRegistry(context,
            TestCallerContext.OperationsReviewer);

        var json = await registry.InvokeAsync(CapabilityNames.FindExistingContractor,
            CapabilityCalls.Arguments(caseId));
        var check = CapabilityCalls.Parse(json).GetProperty("value");

        Assert.True(check.GetProperty("alreadyRegistered").GetBoolean());
        var match = Assert.Single(check.GetProperty("matches").EnumerateArray());
        Assert.Equal("CTR-0412",
            match.GetProperty("contractorId").GetString());
        Assert.Equal("Active",
            match.GetProperty("status").GetString());
        Assert.Equal(["companyName", "contractorId", "fullName", "status"],
            CapabilityCalls.PropertyNames(match));

        // The registry holds tax, payment and contact details. None of it comes
        // back.
        Assert.DoesNotContain("EXAMPLE",
            json,
            StringComparison.Ordinal);
        Assert.DoesNotContain("@tolvanen.example",
            json,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task
        FindExistingContractor_ReportsNoMatch_ForANewSubcontractor()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest());

        await using var context = harness.CreateContext();
        var registry = harness.CreateCapabilityRegistry(context,
            TestCallerContext.OperationsReviewer);

        var check = CapabilityCalls
            .Parse(await registry.InvokeAsync(CapabilityNames.FindExistingContractor,
                CapabilityCalls.Arguments(caseId)))
            .GetProperty("value");

        Assert.False(check.GetProperty("alreadyRegistered").GetBoolean());
        Assert.Empty(check.GetProperty("matches").EnumerateArray());
    }

    [Fact]
    public async Task
        TheRegistry_HoldsExactlyTheFiveCapabilities_AndNoContractorCreationOrApprovalCompletion()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        await using var context = harness.CreateContext();
        var registry = harness.CreateCapabilityRegistry(context,
            TestCallerContext.OperationsReviewer);

        var names = registry.Functions.Select(function => function.Name).ToList();

        // Adding anything to the surface, consequential or not, fails this test
        // until it is decided here.
        Assert.Equal(TheFiveCapabilities.Order(StringComparer.Ordinal),
            names.Order(StringComparer.Ordinal));

        Assert.DoesNotContain(names,
            name =>
            name.Contains("Create",
                StringComparison.OrdinalIgnoreCase)
                || name.Contains("Register",
                    StringComparison.OrdinalIgnoreCase)
                    || name.Contains("Approv",
                        StringComparison.OrdinalIgnoreCase)
                        || name.Contains("Complete",
                            StringComparison.OrdinalIgnoreCase)
                            || name.Contains("Accept",
                                StringComparison.OrdinalIgnoreCase));

        // Every capability on the surface has a decided authority rule.
        Assert.All(names,
            name => Assert.NotNull(CapabilityPolicy.RuleFor(name)));

        // And nothing behind the surface offers creation either. The registry
        // gained a create
        // operation for the contractor handoff, which only the outbox handler
        // calls.
        Assert.Equal(5,
            typeof(IOnboardingCapabilities).GetMethods().Length);
        Assert.Equal(["CreateContractorAsync", "FindAsync", "FindByIdempotencyKeyAsync"],
            typeof(IContractorRegistry).GetMethods().Select(method => method.Name).Order(StringComparer
                .Ordinal));
        Assert.DoesNotContain(typeof(IOnboardingCapabilities).GetMethods(),
            method => method.Name.Contains("Create",
                StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task
        FunctionInvocation_CallsTheCapabilityAModelAsksFor_AndReturnsItsResult()
    {
        await using var harness = await OnboardingTestHarness.CreateAsync();
        var caseId = await harness.CreateCaseInReviewAsync(TestRequests.ThreeDocumentRequest());

        // First reply: ask for the tool. Second reply, once the tool result is
        // in the conversation: answer.
        var model = new FakeChatClient(conversation =>
            conversation.SelectMany(message => message.Contents).OfType<FunctionResultContent>().Any()
                ? new ChatMessage(ChatRole.Assistant,
                    "The engagement allows a maximum daily rate of 900.")
                : new ChatMessage(ChatRole.Assistant,
                    [
                    new FunctionCallContent("call-1",
                        CapabilityNames.GetEngagementRequirements,
                        new Dictionary<string, object?> { [
                            "caseId"
                        ] = caseId.ToString() })
                ]));

        ChatResponse response;

        await using (var context = harness.CreateContext())
        {
            var registry = harness.CreateCapabilityRegistry(context,
                TestCallerContext.OperationsReviewer);
            using var client = new ChatClientBuilder(model).UseFunctionInvocation().Build();

            response = await client.GetResponseAsync("What does the engagement on this case allow?",
                new ChatOptions { Tools = [.. registry.Functions] });
        }

        Assert.Equal(2,
            model.CallCount);
        Assert.Equal(5,
            model.ReceivedTools[
                0
            ].Count);
        Assert.Equal("The engagement allows a maximum daily rate of 900.",
            response.Text);

        var toolResult = Assert.Single(model.ReceivedConversations[
                1
            ].SelectMany(message => message.Contents).OfType<FunctionResultContent>());
        Assert.Equal("call-1",
            toolResult.CallId);

        var result = JsonSerializer.SerializeToElement(toolResult.Result,
            AIJsonUtilities.DefaultOptions);
        Assert.Equal("Completed",
            result.GetProperty("outcome").GetString());
        Assert.Equal(900m,
            result.GetProperty("value").GetProperty("maximumRate").GetDecimal());

        var reloaded = await harness.ReloadAsync(caseId);
        var attempt = Assert.Single(reloaded.CapabilityAttempts);
        Assert.Equal(CapabilityNames.GetEngagementRequirements,
            attempt.Capability);
        Assert.Equal(CapabilityOutcome.Completed,
            attempt.Outcome);
        Assert.Equal(TestCallerContext.OperationsReviewer.Name,
            attempt.CallerName);
    }

    [Fact]
    public void TheProductionChatPipeline_InvokesFunctions()
    {
        // Settings that let the client be built. Nothing is sent, so nothing
        // has to be real.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [
                    "Foundry:Endpoint"
                ] = "https://northglass.services.ai.azure.com",
                [
                    "Foundry:DeploymentName"
                ] = "gpt-4.1-mini",
                [
                    "Foundry:ApiKey"
                ] = "not-a-real-key"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddOnboardingDocumentAnalysis(configuration);

        using var provider = services.BuildServiceProvider();
        var chatClient = provider.GetRequiredService<IChatClient>();

        Assert.NotNull(chatClient.GetService<FunctionInvokingChatClient>());
    }
}
