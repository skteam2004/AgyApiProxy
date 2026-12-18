using System.Collections.Concurrent;

namespace AgyApiProxy.Services;

public sealed record ChatSessionRecord(
    string SessionId,
    string Model,
    string? Title,
    string? SystemInstruction,
    string? AgyConversationId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int MessageCount,
    string? WorkerId = null);

public sealed class SessionStore
{
    private readonly ConcurrentDictionary<string, ChatSessionRecord> _sessions = new(StringComparer.Ordinal);

    public ChatSessionRecord Create(string model, string? title = null, string? systemInstruction = null)
    {
        var now = DateTimeOffset.UtcNow;
        var session = new ChatSessionRecord(
            SessionId: Guid.NewGuid().ToString("N"),
            Model: model,
            Title: title,
            SystemInstruction: systemInstruction,
            AgyConversationId: null,
            CreatedAt: now,
            UpdatedAt: now,
            MessageCount: 0);

        _sessions[session.SessionId] = session;
        return session;
    }

    public ChatSessionRecord? Get(string sessionId) =>
        _sessions.TryGetValue(sessionId, out var session) ? session : null;

    public IReadOnlyList<ChatSessionRecord> List() =>
        _sessions.Values.OrderByDescending(s => s.UpdatedAt).ToList();

    public bool Delete(string sessionId) => _sessions.TryRemove(sessionId, out _);

    public ChatSessionRecord? UpdateAfterTurn(string sessionId, string? agyConversationId, string? workerId = null)
    {
        return _sessions.AddOrUpdate(
            sessionId,
            _ => throw new KeyNotFoundException($"Session '{sessionId}' not found."),
            (_, existing) => existing with
            {
                AgyConversationId = agyConversationId ?? existing.AgyConversationId,
                WorkerId = workerId ?? existing.WorkerId,
                UpdatedAt = DateTimeOffset.UtcNow,
                MessageCount = existing.MessageCount + 1
            });
    }
}
