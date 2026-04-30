using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Agents;
using Microsoft.SemanticKernel.Agents.Chat;
using Microsoft.SemanticKernel.ChatCompletion;


namespace Agents.Backend;
// Create a model to send to the Frontend
public class ChatResponseDto
{
    public string Author { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}
public class AgentOrchestrator
{
    private readonly ChatCompletionAgent _developerAgent;
    private readonly ChatCompletionAgent _auditorAgent;
    
    // Dependency injection
    public AgentOrchestrator(ChatCompletionAgent developerAgent, ChatCompletionAgent auditorAgent)
    {
        _developerAgent = developerAgent;
        _auditorAgent = auditorAgent;
    }

    public async Task<List<ChatResponseDto>> RunOrchestrationAsync(string userRequirement)
    {
        var orchestrationChat = new AgentGroupChat(_developerAgent, _auditorAgent)
        {
            ExecutionSettings = new AgentGroupChatSettings
            {
                // 1. Apply our custom exit condition
                TerminationStrategy = new ApprovalTerminationStrategy
                {
                    // 2. Guardrail: Max turns to prevent token leaks
                    MaximumIterations = 6
                }
            }
        };

        // Add the initial human request to the chat history
        orchestrationChat.AddChatMessage(new ChatMessageContent(AuthorRole.User, userRequirement));
        var chatHistory = new List<ChatResponseDto>();

        await foreach (var response in orchestrationChat.InvokeAsync())
        {
            if (!string.IsNullOrWhiteSpace(response.Content))
            {
                // Optional: Print to console for debugging during tests
                Console.WriteLine($"\n[{response.AuthorName}]:\n{response.Content}");

                // Check if the auditor gave the final approval
                chatHistory.Add(new ChatResponseDto
                {
                    Author = response.AuthorName ?? "System",
                    Message = response.Content
                });
            }
        }

        return chatHistory;
    }
}


public class ApprovalTerminationStrategy : TerminationStrategy
{
    protected override Task<bool> ShouldAgentTerminateAsync(Agent agent, IReadOnlyList<ChatMessageContent> history, CancellationToken cancellationToken)
    {
        // Get last message in chat history
        var lastMessage = history[^1];

        // Ensure the message is not null
        if (lastMessage.Content == null)
        {
            return Task.FromResult(false);
        }

        // Check if the current agent is the Auditor AND if they approved the code
        bool isAuditor = agent.Name == "SecurityAuditor";
        bool isApproved = lastMessage.Content.Contains("APPROVED", StringComparison.OrdinalIgnoreCase);

        if (isAuditor && isApproved)
        {
            return Task.FromResult(true); // Terminate the chat
        }

        return Task.FromResult(false); // Continue the chat loop
    }
}
