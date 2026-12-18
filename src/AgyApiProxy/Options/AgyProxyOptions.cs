using System.Text.RegularExpressions;

namespace AgyApiProxy.Options;

public sealed partial class AgyProxyOptions
{
    public const string SectionName = "AgyProxy";

    public string CliPath { get; set; } = "agy";
    public string DefaultModel { get; set; } = "gemini-4-hydrogen-medium";
    public List<string> AvailableModels { get; set; } =
    [
        "gemini-4-neon-high",
        "gemini-4-neon-medium",
        "gemini-4-neon-low",
        "gemini-4-carbon-high",
        "gemini-4-carbon-medium",
        "gemini-4-carbon-low",
        "gemini-4-hydrogen-high",
        "gemini-4-hydrogen-medium",
        "gemini-4-hydrogen-low"
    ];

    /// <summary>
    /// Optional list of API keys protecting this proxy.
    /// When empty, authentication is bypassed (convenient for localhost development).
    /// </summary>
    public List<string> ApiKeys { get; set; } = [];

    public List<string> AllowedOrigins { get; set; } = ["*"];
    public string SandboxWorkingDirectory { get; set; } = "sandbox-cwd";
    public int MaxConcurrentRequests { get; set; } = 4;
    public int RequestTimeoutSeconds { get; set; } = 120;
    public bool UseSandboxFlag { get; set; } = true;
    public string ChatOnlySystemPrompt { get; set; } =
        "You are a helpful AI assistant. Respond with text only. Do not attempt to read/write files or execute shell commands.";

    public string NormalizeModelName(string? requestedModel)
    {
        if (string.IsNullOrWhiteSpace(requestedModel))
        {
            return DefaultModel;
        }

        var trimmed = requestedModel.Trim();
        if (trimmed.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["models/".Length..];
        }

        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return DefaultModel;
        }

        if (!SafeModelNameRegex().IsMatch(trimmed))
        {
            throw new ArgumentException($"Invalid model name '{requestedModel}'.", nameof(requestedModel));
        }

        return trimmed;
    }

    [GeneratedRegex(@"^[a-zA-Z0-9._\-]{1,128}$")]
    private static partial Regex SafeModelNameRegex();
}
