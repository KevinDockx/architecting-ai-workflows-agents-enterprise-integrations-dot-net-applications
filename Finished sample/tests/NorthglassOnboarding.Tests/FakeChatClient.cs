using Microsoft.Extensions.AI;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// A stand-in for the model. It implements the same <see cref="IChatClient"/>
/// the real
/// Foundry-backed client implements, so the tests exercise the real
/// structured-output,
/// validation, function-invocation and state-transition code with no network
/// and no cost.
///
/// This lives in the test project on purpose. The application never has a fake
/// path.
/// </summary>
internal sealed class FakeChatClient : IChatClient
{
    public const string ModelId = "fake-analysis-model";

    private readonly Func<IReadOnlyList<ChatMessage>, ChatOptions?,
        ChatMessage> _respond;

    /// <summary>Replies to the document text in the last user message, which is
    /// all document analysis needs.</summary>
    public FakeChatClient(Func<string, string> respondToDocumentText)
        : this(messages => new ChatMessage(ChatRole.Assistant,
            respondToDocumentText(messages.Last(message => message.Role == ChatRole.User).Text)))
    {
    }

    /// <summary>
    /// Replies to the whole conversation, which is what a tool-calling exchange
    /// needs: one
    /// reply can ask for a function call, and the next request carries the
    /// function's result.
    /// </summary>
    public FakeChatClient(Func<IReadOnlyList<ChatMessage>, ChatMessage> respondToConversation)
    {
        ArgumentNullException.ThrowIfNull(respondToConversation);
        _respond = (messages,
            _) => respondToConversation(messages);
    }

    /// <summary>
    /// Replies to the conversation and the options it came with, which is what
    /// scripting agents
    /// needs: the instructions and the tools tell the coordinator, the document
    /// specialist and
    /// document analysis apart.
    /// </summary>
    public FakeChatClient(Func<IReadOnlyList<ChatMessage>, ChatOptions?,
            ChatMessage> respondToConversationAndOptions)
    {
        ArgumentNullException.ThrowIfNull(respondToConversationAndOptions);
        _respond = respondToConversationAndOptions;
    }

    public int CallCount { get; private set; }

    /// <summary>The conversation as it stood on each call, in order.</summary>
    public List<IReadOnlyList<ChatMessage>> ReceivedConversations { get; } = [];

    /// <summary>The tools each call was offered, in order.</summary>
    public List<IReadOnlyList<AITool>> ReceivedTools { get; } = [];

    /// <summary>The instructions each call carried, in order.</summary>
    public List<string?> ReceivedInstructions { get; } = [];

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        cancellationToken.ThrowIfCancellationRequested();
        CallCount++;

        IReadOnlyList<ChatMessage> conversation = [.. messages];
        ReceivedConversations.Add(conversation);
        ReceivedTools.Add([.. options?.Tools ?? []]);
        ReceivedInstructions.Add(options?.Instructions);

        return Task.FromResult(new ChatResponse(_respond(conversation,
            options))
        {
            ModelId = ModelId
        });
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The onboarding application never streams.");

    public object? GetService(Type serviceType,
        object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        return serviceKey is null && serviceType == typeof(ChatClientMetadata)
            ? new ChatClientMetadata("fake",
                null,
                ModelId)
            : null;
    }

    public void Dispose()
    {
    }
}
