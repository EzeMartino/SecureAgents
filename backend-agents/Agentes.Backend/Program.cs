#pragma warning disable SKEXP0001 
#pragma warning disable SKEXP0020

using Agents.Backend;
using CSnakes.Runtime;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Agents;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using Microsoft.SemanticKernel.Connectors.Postgres;
using Microsoft.SemanticKernel.Memory;


// 1. Initialize the Web Application Builder instead of a simple Console app
var builder = WebApplication.CreateBuilder(args);

// Add default Aspire services
builder.AddServiceDefaults();

// We configure the Python environment to point to our local virtual environment
var envPath = Path.Combine(builder.Environment.ContentRootPath, ".venv");

builder.Services.WithPython()
    .WithVirtualEnvironment(envPath)
    .FromNuGet("3.12")
    .WithHome(builder.Environment.ContentRootPath);

// 2. Enable CORS so your React frontend (running on localhost:5173) can communicate with this API
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowReactApp",
        policy => policy.WithOrigins("http://localhost:5173")
                        .AllowAnyHeader()
                        .AllowAnyMethod());
});

// 3. Configuration & Secrets
// User Secrets are automatically loaded in development via builder.Configuration
// Safely retrieve the OpenAI API key
string openAIKey = builder.Configuration["ApiKeys:OpenAI"] ?? throw new InvalidOperationException("OpenAI API Key missing.");

// Safely retrieve the connection string
// --- Semantic Memory Configuration (LTM) ---
string dbConnectionString = builder.Configuration.GetConnectionString("AgentsDB")!;

// 1. Create the PostgreSQL store independently
var postgresStore = new PostgresMemoryStore(
    connectionString: dbConnectionString,
    vectorSize: 1536
);

// 2. Build the memory and connect it to the store
var memoryBuilder = new MemoryBuilder();
memoryBuilder.WithOpenAITextEmbeddingGeneration("text-embedding-3-small", openAIKey);
memoryBuilder.WithMemoryStore(postgresStore); // Connect PostgreSQL here

ISemanticTextMemory semanticMemory = memoryBuilder.Build();

// Register it so it is available in the endpoint
builder.Services.AddSingleton(semanticMemory);

// 4. Setup Resilience
// 1. Create a service collection to build our resilient HTTP client
builder.Services.AddHttpClient("ResilientAgentClient")
        .AddStandardResilienceHandler(options =>
        {
            options.Retry.MaxRetryAttempts = 7;
            options.Retry.Delay = TimeSpan.FromSeconds(4);
        });

// Build the application
var app = builder.Build();

// Apply the CORS policy
app.UseCors("AllowReactApp");

app.MapGet("/", () => "Agent API is running perfectly! 🚀");

// 5. Create the API Endpoint (POST /api/orchestrate)
app.MapPost("/api/orchestrate", async (UserRequest req, IHttpClientFactory httpClientFactory, IPythonEnvironment pythonEnv, ISemanticTextMemory memory) =>
{
    const string collectionName = "chat_history";

    // Keep the Python environment injectable for orchestration features that need Python modules.
    _ = pythonEnv;

    try
    {
        // Retrieve the most relevant memories for the current requirement.
        string memoryContext = string.Empty;
        var searchResults = memory.SearchAsync(collectionName, req.Requirement, limit: 2, minRelevanceScore: 0.6);

        await foreach (var item in searchResults)
        {
            memoryContext += $"- {item.Metadata.Text}\n";
        }

        // Inject prior conversation context into the developer agent instructions when available.
        const string baseInstructions = "You are an expert SQL optimization engineer. Provide PostgreSQL code. You MUST use the 'GetDatabaseSchema' tool BEFORE writing queries. If you receive feedback about security, fix the code.";
        string contextualInstructions = string.IsNullOrWhiteSpace(memoryContext)
            ? baseInstructions
            : $"{baseInstructions}\n\nPast conversation context to remember:\n{memoryContext}";

        // Fetch the resilient HTTP client for this specific request
        var httpClient = httpClientFactory.CreateClient("ResilientAgentClient");

        // --- Agent A Setup (Developer - GPT-5.4) ---
        var builderA = Kernel.CreateBuilder();
        builderA.AddOpenAIChatCompletion("gpt-5.4", openAIKey, httpClient: httpClient);
        builderA.Plugins.AddFromObject(new DatabaseSchemaPlugin(dbConnectionString));

        var kernelA = builderA.Build();

        var developerAgent = new ChatCompletionAgent()
        {
            Name = "SqlDeveloper",
            Instructions = contextualInstructions,
            Kernel = kernelA,
            // Explicitly authorize Semantic Kernel to execute the C# function automatically
            Arguments = new KernelArguments(new OpenAIPromptExecutionSettings
            {
                ToolCallBehavior = ToolCallBehavior.AutoInvokeKernelFunctions
            })
        };

        // --- Agent B Setup (Auditor - GPT-5.4-Mini) ---
        var builderB = Kernel.CreateBuilder();
        builderB.AddOpenAIChatCompletion("gpt-5.4-mini", openAIKey, httpClient: httpClient);

        var kernelB = builderB.Build();

        var auditorAgent = new ChatCompletionAgent()
        {
            Name = "SecurityAuditor",
            Instructions = "You are a strict security auditor. Review the SQL code. Review ONLY the code provided by the SqlDeveloper. Do NOT evaluate or complain about the user's original request. You MUST ALWAYS start your response with 'EVALUATION:'. If it is not secure, explain the flaw clearly in text. If the code is secure, your entire reply must be exactly 'EVALUATION: APPROVED'.",
            Kernel = kernelB
        };

        // --- Orchestration Execution ---
        var orchestrator = new AgentOrchestrator(developerAgent, auditorAgent);

        // We pass the requirement coming from the frontend
        var result = await orchestrator.RunOrchestrationAsync(req.Requirement);

        // Store the completed interaction so future requests can retrieve it semantically.
        string finalAgentResponse = string.Join("\n", result.Select(message => $"{message.Author}: {message.Message}"));
        string newMemoryText = $"User asked: {req.Requirement} | Agent replied: {finalAgentResponse}";
        await memory.SaveInformationAsync(
            collection: collectionName,
            text: newMemoryText,
            id: Guid.NewGuid().ToString());

        // Return the chat history as a JSON response
        return Results.Ok(result);
    }
    catch (Exception ex)
    {
        // Handle errors and return a 500 error to the frontend
        return Results.Problem(detail: ex.Message, title: "Orchestration Error");
    }
});

// --- Test CSnakes Python Bridge ---
// We inject IPythonEnvironment directly into the Minimal API endpoint
app.MapGet("/api/test-python", (IPythonEnvironment pythonEnv) =>
{
    try
    {
        // 1. CSnakes generated the method DataAnalyzer() based on my file
        var pyModule = pythonEnv.DataAnalyzer();

        // 2. Execute the native function (CSnakes converts it to PascalCase)
        string finalResult = pyModule.AnalyzeSalesData();

        return Results.Ok(new
        {
            Status = "Success",
            Message = "C# and Python are communicating perfectly!",
            PythonOutput = finalResult
        });
    }
    catch (Exception ex)
    {
        return Results.Problem(detail: ex.Message, title: "Python Interop Error");
    }
});

// Start the web server
app.Run();

// Helper record to map the incoming JSON body from the frontend
public record UserRequest(string Requirement);
