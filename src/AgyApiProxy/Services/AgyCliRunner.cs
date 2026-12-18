using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgyApiProxy.Models;
using AgyApiProxy.Options;
using Microsoft.Extensions.Options;

namespace AgyApiProxy.Services;

public sealed partial class AgyCliRunner : IAgyCliRunner, IDisposable
{
    private readonly IOptions<AgyProxyOptions> _options;
    private readonly ILogger<AgyCliRunner> _logger;
    private readonly SemaphoreSlim _concurrencyGate;
    private readonly SemaphoreSlim _modelsCacheLock = new(1, 1);
    private int _activeRequests;

    private IReadOnlyList<AgyModelDescriptor>? _cachedModels;
    private DateTimeOffset _modelsCacheExpiry = DateTimeOffset.MinValue;

    public AgyCliRunner(IOptions<AgyProxyOptions> options, ILogger<AgyCliRunner> logger)
    {
        _options = options;
        _logger = logger;
        var maxConcurrent = Math.Max(1, options.Value.MaxConcurrentRequests);
        _concurrencyGate = new SemaphoreSlim(maxConcurrent, maxConcurrent);
    }

    public int ActiveRequests => Volatile.Read(ref _activeRequests);

    public async IAsyncEnumerable<AgyStreamEvent> StreamAsync(
        AgyRunRequest request,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var opts = _options.Value;
        var timeoutSeconds = request.TimeoutSeconds ?? opts.RequestTimeoutSeconds;
        var timeout = TimeSpan.FromSeconds(Math.Max(5, timeoutSeconds));

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(timeout);
        var effectiveCt = linkedCts.Token;

        var acquired = await _concurrencyGate.WaitAsync(TimeSpan.FromSeconds(15), effectiveCt);
        if (!acquired)
        {
            throw new InvalidOperationException("Proxy concurrency limit reached. Please retry shortly.");
        }

        Interlocked.Increment(ref _activeRequests);
        Process? process = null;
        var tempImageFiles = new List<string>();

        try
        {
            var workingDir = EnsureSandboxWorkingDirectory(opts.SandboxWorkingDirectory);
            var effectivePrompt = request.Prompt;

            if (request.Images is { Count: > 0 })
            {
                tempImageFiles = SaveTempImages(workingDir, request.Images);
                if (tempImageFiles.Count > 0)
                {
                    var imgNote = new StringBuilder();
                    imgNote.AppendLine(effectivePrompt);
                    imgNote.AppendLine();
                    imgNote.AppendLine("[Attached Images - inspect these files using view_file to answer the user's request]");
                    foreach (var file in tempImageFiles)
                    {
                        imgNote.AppendLine($"- {file}");
                    }
                    effectivePrompt = imgNote.ToString().Trim();
                }
            }

            var startInfo = BuildStartInfo(opts, request with { Prompt = effectivePrompt }, workingDir, (int)timeout.TotalSeconds);

            process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            if (!process.Start())
            {
                throw new InvalidOperationException($"Failed to start agy CLI at '{opts.CliPath}'.");
            }

            // Capture stderr concurrently to avoid pipe deadlocks
            var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

            // Send prompt via --input-format stream-json on UTF-8 stdin (no Windows 32KB arg limit!)
            var inputFrame = JsonSerializer.Serialize(new
            {
                @event = "user",
                message = new { content = effectivePrompt }
            });
            await process.StandardInput.WriteLineAsync(inputFrame.AsMemory(), effectiveCt);
            await process.StandardInput.FlushAsync(effectiveCt);
            process.StandardInput.Close();

            using var killReg = effectiveCt.Register(() => TryKillProcess(process));

            var sawResult = false;
            while (true)
            {
                string? line;
                try
                {
                    line = await process.StandardOutput.ReadLineAsync(effectiveCt);
                }
                catch (OperationCanceledException)
                {
                    TryKillProcess(process);
                    throw;
                }

                if (line is null)
                {
                    break;
                }

                var evt = AgyStreamParser.ParseLine(line);
                if (evt is null)
                {
                    continue;
                }

                if (evt.Type == AgyEventType.Result)
                {
                    sawResult = true;
                }

                yield return evt;
            }

            await process.WaitForExitAsync(effectiveCt);
            var stderr = await stderrTask;

            if (process.ExitCode != 0 && !sawResult)
            {
                var errMsg = string.IsNullOrWhiteSpace(stderr)
                    ? $"agy CLI exited with code {process.ExitCode}."
                    : stderr.Trim();
                _logger.LogWarning("agy CLI exited with code {ExitCode}: {Stderr}", process.ExitCode, errMsg);
                yield return new AgyStreamEvent(AgyEventType.Error, ErrorMessage: errMsg);
            }
        }
        finally
        {
            if (process is not null)
            {
                TryKillProcess(process);
                process.Dispose();
            }

            foreach (var file in tempImageFiles)
            {
                try { if (File.Exists(file)) File.Delete(file); } catch { /* ignore cleanup error */ }
            }

            Interlocked.Decrement(ref _activeRequests);
            _concurrencyGate.Release();
        }
    }

    public async Task<AgyRunResult> RunAsync(AgyRunRequest request, CancellationToken ct)
    {
        var sb = new StringBuilder();
        string? conversationId = request.ConversationId;
        string status = "SUCCESS";
        string? errorMessage = null;
        string? fullResponse = null;
        AgyTokenUsage? usage = null;

        await foreach (var evt in StreamAsync(request, ct))
        {
            conversationId ??= evt.ConversationId;
            if (evt.Usage is not null)
            {
                usage = evt.Usage;
            }

            switch (evt.Type)
            {
                case AgyEventType.TextDelta when !string.IsNullOrEmpty(evt.TextDelta):
                    sb.Append(evt.TextDelta);
                    break;

                case AgyEventType.Result:
                    if (!string.IsNullOrEmpty(evt.ConversationId))
                    {
                        conversationId = evt.ConversationId;
                    }
                    if (!string.IsNullOrEmpty(evt.FullResponse))
                    {
                        fullResponse = evt.FullResponse;
                    }
                    if (!string.IsNullOrEmpty(evt.Status))
                    {
                        status = evt.Status;
                    }
                    if (!string.IsNullOrEmpty(evt.ErrorMessage))
                    {
                        errorMessage = evt.ErrorMessage;
                    }
                    break;

                case AgyEventType.Error:
                    status = "ERROR";
                    errorMessage = evt.ErrorMessage ?? "Unknown agy CLI error.";
                    break;
            }
        }

        var text = !string.IsNullOrEmpty(fullResponse) ? fullResponse : sb.ToString();
        return new AgyRunResult(text, conversationId, status, usage, errorMessage);
    }

    public async Task<IReadOnlyList<AgyModelDescriptor>> ListModelsAsync(CancellationToken ct)
    {
        if (_cachedModels is not null && DateTimeOffset.UtcNow < _modelsCacheExpiry)
        {
            return _cachedModels;
        }

        await _modelsCacheLock.WaitAsync(ct);
        try
        {
            if (_cachedModels is not null && DateTimeOffset.UtcNow < _modelsCacheExpiry)
            {
                return _cachedModels;
            }

            var discovered = await TryFetchModelsFromCliAsync(ct);
            if (discovered.Count > 0)
            {
                _cachedModels = discovered;
                _modelsCacheExpiry = DateTimeOffset.UtcNow.AddMinutes(5);
                return _cachedModels;
            }
        }
        finally
        {
            _modelsCacheLock.Release();
        }

        return _options.Value.AvailableModels
            .Select(m => new AgyModelDescriptor(m, m))
            .ToList();
    }

    public async Task<IReadOnlyList<AgyConversationSummary>> ListConversationsAsync(int limit, CancellationToken ct)
    {
        var results = new List<AgyConversationSummary>();
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

            var startInfo = new ProcessStartInfo
            {
                FileName = _options.Value.CliPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("conversations");
            startInfo.ArgumentList.Add("list");
            startInfo.ArgumentList.Add("--sort");
            startInfo.ArgumentList.Add("age");
            startInfo.ArgumentList.Add("--limit");
            startInfo.ArgumentList.Add(Math.Clamp(limit, 0, 200).ToString());

            using var proc = Process.Start(startInfo);
            if (proc is null) return results;

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);
            var output = await stdoutTask;
            _ = await stderrTask;

            if (proc.ExitCode != 0) return results;

            foreach (var rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var match = ConversationLineRegex().Match(rawLine.TrimEnd());
                if (!match.Success) continue;

                results.Add(new AgyConversationSummary(
                    Id: match.Groups["id"].Value,
                    Size: match.Groups["size"].Value.Trim(),
                    Modified: match.Groups["modified"].Value.Trim(),
                    Status: match.Groups["status"].Value.Trim(),
                    Title: match.Groups["title"].Value.Trim()));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to list agy conversations.");
        }

        return results;
    }

    public async Task<bool> DeleteConversationAsync(string conversationId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(conversationId) || !SafeConversationIdRegex().IsMatch(conversationId))
        {
            return false;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

            var startInfo = new ProcessStartInfo
            {
                FileName = _options.Value.CliPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("conversations");
            startInfo.ArgumentList.Add("clean");
            startInfo.ArgumentList.Add("--yes");
            startInfo.ArgumentList.Add(conversationId.Trim());

            using var proc = Process.Start(startInfo);
            if (proc is null) return false;

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);
            await Task.WhenAll(stdoutTask, stderrTask);
            return proc.ExitCode == 0;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete agy conversation {ConversationId}.", conversationId);
            return false;
        }
    }

    private static List<string> SaveTempImages(string workingDir, IReadOnlyList<ImageAttachment> images)
    {
        var saved = new List<string>();
        var uploadDir = Path.Combine(workingDir, "_uploads");
        Directory.CreateDirectory(uploadDir);

        foreach (var img in images)
        {
            try
            {
                var rawBase64 = img.Base64Data;
                var commaIdx = rawBase64.IndexOf(',');
                if (rawBase64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && commaIdx >= 0)
                {
                    rawBase64 = rawBase64[(commaIdx + 1)..];
                }

                var bytes = Convert.FromBase64String(rawBase64);
                var ext = img.MimeType.ToLowerInvariant() switch
                {
                    "image/jpeg" or "image/jpg" => ".jpg",
                    "image/webp" => ".webp",
                    "image/gif" => ".gif",
                    _ => ".png"
                };

                var filePath = Path.Combine(uploadDir, $"{Guid.NewGuid():N}{ext}");
                File.WriteAllBytes(filePath, bytes);
                saved.Add(filePath);
            }
            catch
            {
                // Skip invalid base64 payloads
            }
        }

        return saved;
    }

    [GeneratedRegex(@"^(?<id>[0-9a-fA-F\-]{8,64})\s+(?<size>\d+(?:\.\d+)?\s*(?:B|KB|MB|GB))\s+(?<modified>\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2})\s+(?<status>\S+)\s+(?<title>.+)$")]
    private static partial Regex ConversationLineRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9\-]{8,64}$")]
    private static partial Regex SafeConversationIdRegex();

    public async Task<bool> CheckHealthAsync(CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));

            var startInfo = new ProcessStartInfo
            {
                FileName = _options.Value.CliPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("--help");

            using var proc = Process.Start(startInfo);
            if (proc is null)
            {
                return false;
            }

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);
            await Task.WhenAll(stdoutTask, stderrTask);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private async Task<List<AgyModelDescriptor>> TryFetchModelsFromCliAsync(CancellationToken ct)
    {
        var results = new List<AgyModelDescriptor>();
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

            var startInfo = new ProcessStartInfo
            {
                FileName = _options.Value.CliPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("models");

            using var proc = Process.Start(startInfo);
            if (proc is null)
            {
                return results;
            }

            var outputTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);
            var output = await outputTask;
            _ = await stderrTask;

            if (proc.ExitCode != 0)
            {
                return results;
            }

            foreach (var rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.Trim();
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("Fetching", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var parts = line.Split('\t', 2, StringSplitOptions.TrimEntries);
                var id = parts[0];
                if (string.IsNullOrWhiteSpace(id) || id.Contains(' '))
                {
                    continue;
                }

                var displayName = parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1]) ? parts[1] : id;
                results.Add(new AgyModelDescriptor(id, displayName));
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not dynamically list models from agy CLI; falling back to config.");
        }

        return results;
    }

    private static ProcessStartInfo BuildStartInfo(
        AgyProxyOptions opts,
        AgyRunRequest request,
        string workingDir,
        int timeoutSeconds)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = opts.CliPath,
            WorkingDirectory = workingDir,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };

        startInfo.ArgumentList.Add("--input-format");
        startInfo.ArgumentList.Add("stream-json");
        startInfo.ArgumentList.Add("--output-format");
        startInfo.ArgumentList.Add("stream-json");
        startInfo.ArgumentList.Add("--disable-slash-commands");

        if (opts.UseSandboxFlag)
        {
            startInfo.ArgumentList.Add("--sandbox");
        }

        if (!string.IsNullOrWhiteSpace(request.Model))
        {
            startInfo.ArgumentList.Add("--model");
            startInfo.ArgumentList.Add(request.Model);
        }

        if (!string.IsNullOrWhiteSpace(request.ConversationId))
        {
            startInfo.ArgumentList.Add("--conversation");
            startInfo.ArgumentList.Add(request.ConversationId);
        }

        if (!string.IsNullOrWhiteSpace(request.JsonSchema))
        {
            startInfo.ArgumentList.Add("--json-schema");
            startInfo.ArgumentList.Add(request.JsonSchema);
        }

        startInfo.ArgumentList.Add("--print-timeout");
        startInfo.ArgumentList.Add($"{timeoutSeconds}s");

        return startInfo;
    }

    private static string EnsureSandboxWorkingDirectory(string configuredPath)
    {
        var fullPath = Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configuredPath));

        Directory.CreateDirectory(fullPath);
        return fullPath;
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Ignore race conditions when process has already exited
        }
    }

    public void Dispose()
    {
        _concurrencyGate.Dispose();
        _modelsCacheLock.Dispose();
    }
}
