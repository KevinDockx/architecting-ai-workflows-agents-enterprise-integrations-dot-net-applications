using Microsoft.Extensions.AI;

namespace NorthglassOnboarding.Infrastructure.Analysis;

/// <summary>
/// How the chat pipeline handles tool calls, for every model call this
/// application makes. The
/// composition root and the tests both use it, so the tests exercise the
/// production setting.
/// </summary>
internal static class ModelPipeline
{
    public static void ConfigureFunctionInvocation(FunctionInvokingChatClient functionInvocation)
    {
        ArgumentNullException.ThrowIfNull(functionInvocation);

        // A call to a function the request never registered ends the loop and
        // comes back to the
        // caller unexecuted, together with every other call in the same
        // response. The caller
        // refuses it and records the refusal. Left at the default, the client
        // would quietly tell
        // the model "not found" and the application would never learn that it
        // asked.
        functionInvocation.TerminateOnUnknownCalls = true;

        // Capabilities share one unit of work per run, so they are called one
        // at a time.
        functionInvocation.AllowConcurrentInvocation = false;
    }
}
