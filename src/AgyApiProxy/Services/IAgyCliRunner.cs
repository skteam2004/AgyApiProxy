using AgyApiProxy.Models;

namespace AgyApiProxy.Services;

public interface IAgyCliRunner
{
    int ActiveRequests { get; }
    IAsyncEnumerable<AgyStreamEvent> StreamAsync(AgyRunRequest request, CancellationToken ct);
    Task<AgyRunResult> RunAsync(AgyRunRequest request, CancellationToken ct);
    Task<IReadOnlyList<AgyModelDescriptor>> ListModelsAsync(CancellationToken ct);
    Task<IReadOnlyList<AgyConversationSummary>> ListConversationsAsync(int limit, CancellationToken ct);
    Task<bool> DeleteConversationAsync(string conversationId, CancellationToken ct);
    Task<bool> CheckHealthAsync(CancellationToken ct);
    Task<WorkerImageBytes?> TryReadGeneratedImageAsync(
        string? responseText,
        string? conversationId,
        string? workerId,
        CancellationToken ct) => Task.FromResult<WorkerImageBytes?>(null);
    IReadOnlyList<WorkerStatusSnapshot> GetWorkerStatuses() => [];
}
