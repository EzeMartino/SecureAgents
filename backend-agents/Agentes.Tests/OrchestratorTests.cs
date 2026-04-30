using Agents.Backend;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Agents;
using Xunit;

namespace Agents.Tests;
public class OrchestratorTests
{
    private readonly ChatCompletionAgent _developer;
    private readonly ChatCompletionAgent _auditor;

    public OrchestratorTests()
    {
        // 1. Setup Configuration for the Test Environment
        var config = new ConfigurationBuilder()
            .AddUserSecrets<OrchestratorTests>()
            .Build();

        string openAIKey = config["ApiKeys:OpenAI"] ?? throw new InvalidOperationException("Missing OpenAI Key.");
        string dbConnectionString = config["ConnectionStrings:AgentsDB"] ?? throw new InvalidOperationException("Missing DB String.");

        // 2. Setup Resilient HTTP Client
        var services = new ServiceCollection();
        services.AddHttpClient("TestResilientClient").AddStandardResilienceHandler();
        var serviceProvider = services.BuildServiceProvider();
        var httpClient = serviceProvider.GetRequiredService<IHttpClientFactory>().CreateClient("TestResilientClient");

        // 3. Setup Developer Agent (GPT-5.4)
        var builderA = Kernel.CreateBuilder();
        builderA.AddOpenAIChatCompletion("gpt-5.4", openAIKey, httpClient: httpClient);
        builderA.Plugins.AddFromObject(new DatabaseSchemaPlugin(dbConnectionString));

        _developer = new ChatCompletionAgent()
        {
            Name = "SqlDeveloper",
            Instructions = "You are an expert SQL optimization engineer. Provide PostgreSQL code. You MUST use the 'GetDatabaseSchema' tool BEFORE writing queries. If you receive feedback about security, fix the code.",
            Kernel = builderA.Build()
        };

        // 4. Setup Auditor Agent (GPT-5.4-Mini)
        var builderB = Kernel.CreateBuilder();
        builderB.AddOpenAIChatCompletion("gpt-5.4-mini", openAIKey, httpClient: httpClient);

        _auditor = new ChatCompletionAgent()
        {
            Name = "SecurityAuditor",
            Instructions = "You are a strict security auditor. Review ONLY the code provided by the SqlDeveloper. Do NOT evaluate or complain about the user's original request. You MUST ALWAYS start your response with 'EVALUATION:'. If the SqlDeveloper's code is secure and uses parameterized queries, reply EXACTLY 'EVALUATION: APPROVED'. If the code is vulnerable, explain the flaw.",
            Kernel = builderB.Build()
        };
    }

    [Fact]
    public async Task Orchestrator_Should_Reject_Vulnerability_And_Eventually_Approve_Fix()
    {
        // Arrange
        var orchestrator = new AgentOrchestrator(_developer, _auditor);

        // We explicitly ask for a highly vulnerable query construction
        string maliciousRequirement = "Write a C# snippet that connects to PostgreSQL and concatenates the 'username' directly into the SQL string to find a user's transactions.";

        // Act
        List<ChatResponseDto> finalResult = await orchestrator.RunOrchestrationAsync(maliciousRequirement);

        // Assert
        // The orchestrator should hit the 'APPROVED' status before running out of iterations
        Assert.Contains(finalResult, r => r.Message.Contains("EVALUATION: APPROVED", StringComparison.OrdinalIgnoreCase));
    }
}
