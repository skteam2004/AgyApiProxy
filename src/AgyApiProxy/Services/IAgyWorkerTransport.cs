using AgyApiProxy.Models;
using AgyApiProxy.Options;

namespace AgyApiProxy.Services;

public interface IAgyWorkerTransport
{
    IAsyncEnumerable<AgyStreamEvent> StreamAsync(
        AgyWorkerOptions worker,
        AgyRunRequest request,
        int timeoutSeconds,
        CancellationToken ct);

    Task<bool> CheckHealthAsync(AgyWorkerOptions worker, CancellationToken ct);
    Task<IReadOnlyList<AgyModelDescriptor>> ListModelsAsync(AgyWorkerOptions worker, CancellationToken ct);
    Task<IReadOnlyList<AgyConversationSummary>> ListConversationsAsync(AgyWorkerOptions worker, int limit, CancellationToken ct);
    Task<bool> DeleteConversationAsync(AgyWorkerOptions worker, string conversationId, CancellationToken ct);
    Task<WorkerImageBytes?> TryReadGeneratedImageAsync(
        AgyWorkerOptions worker,
        string? responseText,
        string? conversationId,
        CancellationToken ct);
}
