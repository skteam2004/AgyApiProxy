<div align="center">

# ⚡ AgyApiProxy

**Drop-in Google AI Studio (Gemini) & OpenAI-Compatible HTTP/SSE Proxy + Multi-Account Docker Worker Pool for Antigravity CLI (`agy`)**

[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/)
[![ASP.NET Core](https://img.shields.io/badge/ASP.NET%20Core-Minimal%20API-512BD4?style=flat-square)](https://learn.microsoft.com/aspnet/core/)
[![Docker](https://img.shields.io/badge/Docker-Multi--Account%20Pool-2496ED?style=flat-square&logo=docker&logoColor=white)](#-multi-account-docker-worker-pool)
[![Scalar](https://img.shields.io/badge/Docs-Scalar%20OpenAPI-000000?style=flat-square)](https://scalar.com/)
[![Tests](https://img.shields.io/badge/Tests-29%20Passed-2ea44f?style=flat-square)](#development--testing)

Expose your local **Antigravity CLI (`agy`)** — or a load-balanced pool of isolated **Docker `agy` accounts** — over standard **Google AI Studio Gemini REST API**, **OpenAI Chat / Vision / Image Generation & Image-to-Image API**, and **Session API**, complete with **Scalar API Docs**, a built-in **✨ AI Chat** UI, automatic quota failover, and context re-hydration.

[Quick Start](#-quick-start) · [Docker Worker Pool](#-multi-account-docker-worker-pool) · [API Reference](#-api-reference) · [Integration Examples](#-integration-examples) · [Configuration](#-configuration) · [Security](#-security--safety)

</div>

---

## ✨ Features

- **Multi-Account Docker Worker Pool (`AgyWorkerAgent`)**
  - Run `N` isolated Docker containers (`agy-acc1..N`), each authenticated with its own Google account and running a tiny ASP.NET Core Minimal API (`AgyWorkerAgent`) streaming raw NDJSON.
  - **Least-Busy + Round-Robin Load Balancing** with per-worker concurrency gates (`SemaphoreSlim`).
  - **Transparent Pre-Delta Failover & Cooldown**: Buffers `init` / `step_update` frames before the first content token; if a worker hits `429` quota, auth, or transport errors, `AgyApiProxy` cools it down and seamlessly retries on another healthy container without exposing errors to the client.
  - **Auto Context Re-hydration**: Keeps a bounded conversation cache (`ConversationHistoryStore`, 200 conversations × 30 turns, persisted to `sandbox-cwd/_conversation_history.json`) and automatically restores conversation context when a pinned container goes offline or hits quota.
  - **Instant Recovery Probe**: Freshly restarted containers recover immediately on the first request when no other healthy worker is available.
  - **One-Flag Mode Switch**: Flip `"UseWorkerPool": true / false` in config to toggle between Docker Worker Pool and local host `agy` CLI without deleting your worker list.
- **Google AI Studio Drop-in Compatibility (`/v1beta` & `/v1`)**
  - Supports `:generateContent`, `:streamGenerateContent` (`?alt=sse` and JSON array), `:countTokens`, and `GET /models`.
  - Uses your exact `agy` model IDs directly (dynamically discovered via `agy models`).
  - Supports `?key=`, `x-goog-api-key` header, and `Authorization: Bearer` authentication.
- **OpenAI-Compatible API (`/v1` & `/v1beta/openai`)**
  - `POST /v1/chat/completions` with non-streaming JSON and real-time SSE (`stream: true`).
  - **OpenAI Vision** (`image_url` base64 data URIs) & **Gemini `inlineData`** image attachments.
  - **Image Generation & Image-to-Image Editing** (`POST /v1/images/generations`) supporting `b64_json`, `url`, `images` (base64 reference), and `source_image_url` (chain edits from `/_generated/...`).
- **Session & Antigravity History (`/api`)**
  - Persistent multi-turn conversations backed by `agy --conversation <id>` to maximize prompt caching.
  - Browse, resume, and clean saved Antigravity CLI conversations (`GET/DELETE /api/agy/conversations`).
- **Built-in Scalar UI & ✨ AI Chat Assistant**
  - Modern interactive OpenAPI docs at `/scalar/v1` with Vietnamese field descriptions and `#ai-chat` persistent landing route.
  - Built-in **`/chat`** UI with live **Worker Pool status dashboard**, per-message **worker badges (`acc1` / `acc2` / `acc3`)**, `Ctrl+V` image attachments, **in-chat Image Generation & Image-to-Image editing** (`✨` toggle or `/image <prompt>`), and right-side history sidebar.

---

## 🏗 Architecture

```mermaid
flowchart LR
    Client["Client / SDK / VS Code / /chat"]
    Client -->|"HTTP / SSE\n?key= | x-goog-api-key | Bearer"| MW["ASP.NET Core Pipeline\n(CORS · Constant-Time Auth · Static /_generated)"]
    MW --> EP["Endpoints\nGemini · OpenAI · Sessions · Health"]
    EP --> Runner["AgyCliRunner (Orchestrator)\nPre-Delta Failover · Context Re-hydration"]
    Runner --> Pool["WorkerPoolManager\nLeast-Busy · Cooldown · Affinity"]
    Runner --> History["ConversationHistoryStore\nBounded LRU + JSON Cache"]
    Runner -->|"UseWorkerPool = false"| LocalT["LocalWorkerTransport\n(Host agy CLI)"]
    Runner -->|"UseWorkerPool = true"| HttpT["HttpWorkerTransport\n(NDJSON Streaming)"]
    HttpT -->|"127.0.0.1:5101"| W1["Docker agy-acc1\nAgyWorkerAgent -> agy"]
    HttpT -->|"127.0.0.1:5102"| W2["Docker agy-acc2\nAgyWorkerAgent -> agy"]
    HttpT -->|"127.0.0.1:5103"| W3["Docker agy-acc3\nAgyWorkerAgent -> agy"]
```

---

## 🚀 Quick Start

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- **Antigravity CLI (`agy`)** on your host *(for Local CLI mode)* — **or** **Docker Desktop** *(for Multi-Account Worker Pool mode)*

### Run Locally (Single Host Account)

```powershell
git clone https://github.com/skteam2004/AgyApiProxy.git
cd AgyApiProxy
dotnet run --project src\AgyApiProxy
```

By default, the server starts at **`http://localhost:5040`** *(via `launchSettings.json`)*:

| URL | Description |
| :--- | :--- |
| `/` → `/scalar/v1#ai-chat` | **Scalar API Docs** landing directly on the embedded **✨ AI Chat** |
| `/chat` | Standalone **AI Chat, Image Generator & Pool Monitor** UI |
| `/openapi/v1.json` | OpenAPI 3.x JSON specification |
| `/health` | Health check (`mode`, `cliAvailable`, `workers[]` pool status) |

> **Expose to LAN / VPS:** Run with `--urls http://0.0.0.0:5040` and configure `"ApiKeys"` before exposing outside localhost.

---

## 🐳 Multi-Account Docker Worker Pool

Scale across multiple Google accounts with zero token collisions using `docker/docker-compose.yml`:

### 1. Build & Start 3 Isolated Worker Containers
```powershell
docker compose -f docker/docker-compose.yml up -d --build
```
This builds `agy-worker:latest` (ASP.NET Core 10 + official Linux `agy` CLI) and starts `agy-acc1` (`:5101`), `agy-acc2` (`:5102`), and `agy-acc3` (`:5103`) bound strictly to `127.0.0.1` with persistent volumes in `docker/worker-data/` *(gitignored)*.

### 2. Sign In Each Account Headlessly (`--no-browser`)
```powershell
docker exec -it agy-acc1 agy login --no-browser
docker exec -it agy-acc2 agy login --no-browser
docker exec -it agy-acc3 agy login --no-browser
```
Verify all 3 accounts:
```powershell
docker exec -it agy-acc1 agy login --status
docker exec -it agy-acc2 agy login --status
docker exec -it agy-acc3 agy login --status
```

### 3. Enable the Worker Pool in `appsettings.Development.json`
Copy the pool configuration from `docker/appsettings.pool.example.json` into `src/AgyApiProxy/appsettings.Development.json` and run `AgyApiProxy`:
```powershell
dotnet run --project src\AgyApiProxy
```
Check `http://localhost:5040/health` to confirm `"mode": "worker-pool"` and all workers `"healthy"`.

---

## ⚙️ Configuration

Edit `src/AgyApiProxy/appsettings.json` (or put local keys & worker secrets in `src/AgyApiProxy/appsettings.Development.json`, which is gitignored):

```json
{
  "AgyProxy": {
    "CliPath": "agy",
    "DefaultModel": "gemini-4-hydrogen-medium",
    "AvailableModels": [
      "gemini-4-neon-high",
      "gemini-4-neon-xhigh",
      "gemini-4-neon-medium",
      "gemini-4-neon-low",
      "gemini-4-carbon-high",
      "gemini-4-carbon-medium",
      "gemini-4-carbon-low",
      "gemini-4-hydrogen-high",
      "gemini-4-hydrogen-xhigh",
      "gemini-4-hydrogen-medium",
      "gemini-4-hydrogen-low"
    ],
    "ApiKeys": [],
    "AllowedOrigins": ["*"],
    "SandboxWorkingDirectory": "sandbox-cwd",
    "MaxConcurrentRequests": 4,
    "RequestTimeoutSeconds": 120,
    "UseSandboxFlag": true,
    "UseWorkerPool": true,
    "QuotaCooldownSeconds": 120,
    "ErrorCooldownSeconds": 30,
    "MaxFailoverAttempts": 3,
    "FallbackOnPinnedWorkerQuota": false,
    "Workers": []
  }
}
```

| Option | Default | Description |
| :--- | :--- | :--- |
| `CliPath` | `"agy"` | Executable name/path when running in Local CLI mode |
| `DefaultModel` | `"gemini-4-hydrogen-medium"` | Fallback model when request omits `model` |
| `ApiKeys` | `[]` | Secret keys protecting proxy endpoints. Leave `[]` to disable auth in local dev |
| `UseWorkerPool` | `true` | Toggle between Docker/HTTP Worker Pool (`true` + non-empty `Workers`) and Local CLI (`false`) |
| `Workers` | `[]` | Array of `{ Id, BaseUrl, ApiSecret, MaxConcurrentRequests, Enabled }` worker nodes |
| `QuotaCooldownSeconds` | `120` | Cooldown duration when a worker returns `429` / quota exhausted |
| `ErrorCooldownSeconds` | `30` | Cooldown duration when a worker is unreachable / returns transport error |
| `MaxFailoverAttempts` | `3` | Maximum workers to try before returning an error |
| `FallbackOnPinnedWorkerQuota` | `false` | When `true`, automatically fails over pinned conversations to another worker with Context Re-hydration |
| `MaxConcurrentRequests` | `4` | Maximum parallel local `agy` CLI processes (in Local CLI mode) |
| `RequestTimeoutSeconds` | `120` | Request timeout in seconds (image generation/editing uses `Math.Max(value, 180)`) |

---

## 📡 API Reference

### Google AI Studio (Gemini API)
| Method | Endpoint | Description |
| :--- | :--- | :--- |
| `GET` | `/v1beta/models` · `/v1/models` | List available `agy` models (`models/{id}`) |
| `GET` | `/v1beta/models/{model}` | Get single model metadata |
| `POST` | `/v1beta/models/{model}:generateContent` | Non-streaming generation (text + `inlineData` images) |
| `POST` | `/v1beta/models/{model}:streamGenerateContent?alt=sse` | Real-time SSE streaming (omit `alt=sse` for JSON array) |
| `POST` | `/v1beta/models/{model}:countTokens` | Estimate input token count |

### OpenAI-Compatible API
| Method | Endpoint | Description |
| :--- | :--- | :--- |
| `GET` | `/v1beta/openai/models` · `/v1/models` *(Bearer)* | List models in OpenAI `list` format |
| `POST` | `/v1/chat/completions` · `/v1beta/openai/chat/completions` | Chat completions (`stream: true/false` + Vision `image_url`) |
| `POST` | `/v1/images/generations` · `/v1beta/openai/images/generations` | Image generation & Image-to-Image editing (`b64_json`, `url`, `images`, `source_image_url`, returns `X-Agy-Worker` header) |

### Sessions, History & System
| Method | Endpoint | Description |
| :--- | :--- | :--- |
| `POST` | `/api/sessions` | Create a persistent session |
| `GET` | `/api/sessions` · `/api/sessions/{sessionId}` | List or inspect sessions |
| `DELETE` | `/api/sessions/{sessionId}` | Delete a session |
| `POST` | `/api/sessions/{sessionId}/chat` | Send message reusing `agy --conversation` |
| `POST` | `/api/chat` | Quick chat (optional `conversationId`, `images`, `stream`) |
| `GET` | `/api/agy/conversations` | List saved Antigravity CLI conversations (aggregated across healthy workers) |
| `DELETE` | `/api/agy/conversations/{conversationId}` | Clean a saved Antigravity CLI conversation |
| `GET` | `/health` | Public health, active mode (`worker-pool` / `local-cli`), and per-worker pool status |

---

## 🔌 Integration Examples

### 1. Google AI Studio SDK (`@google/genai` — JS/TS)
```ts
import { GoogleGenAI } from "@google/genai";

const ai = new GoogleGenAI({
  apiKey: "your-proxy-key",
  httpOptions: { baseUrl: "http://localhost:5040" },
});

const response = await ai.models.generateContent({
  model: "gemini-4-hydrogen-medium",
  contents: "Explain ASP.NET Core Minimal APIs in 2 sentences.",
});

console.log(response.text);
```

### 2. OpenAI-Compatible Chat (`curl`)
```bash
curl -X POST http://localhost:5040/v1/chat/completions \
  -H "Authorization: Bearer your-proxy-key" \
  -H "Content-Type: application/json" \
  -d '{
    "model": "gemini-4-hydrogen-medium",
    "messages": [{ "role": "user", "content": "Hello from AgyApiProxy!" }],
    "stream": false
  }'
```

### 3. Image Generation & Image-to-Image Editing (`POST /v1/images/generations`)
```bash
# Generate a new image
curl -X POST http://localhost:5040/v1/images/generations \
  -H "Authorization: Bearer your-proxy-key" \
  -H "Content-Type: application/json" \
  -d '{
    "prompt": "A cute fluffy cat sitting by a sunny window, cinematic lighting",
    "size": "1:1",
    "response_format": "url"
  }'

# Edit the previously generated image (Image-to-Image)
curl -X POST http://localhost:5040/v1/images/generations \
  -H "Authorization: Bearer your-proxy-key" \
  -H "Content-Type: application/json" \
  -d '{
    "prompt": "Keep the same cat and move it onto a sunny green lawn outdoors",
    "source_image_url": "/_generated/<filename>.jpg",
    "response_format": "url"
  }'
```

---

## 🔒 Security & Safety

- **Chat-Only Isolation**: Never passes `--dangerously-skip-permissions`. Runs `agy` inside an isolated empty `sandbox-cwd` directory with `--sandbox` and `--disable-slash-commands`.
- **Worker Secret & Localhost Binding**: `AgyWorkerAgent` binds to `127.0.0.1:510x` and validates `X-Worker-Secret` with constant-time comparison (`CryptographicOperations.FixedTimeEquals`).
- **No Shell Injection & Path Traversal Guards**: Uses `ProcessStartInfo.ArgumentList` (`UseShellExecute = false`), pipes prompts via UTF-8 `stdin`, and validates generated image paths inside `brain/` and `_generated/`.
- **Clean Process Cancellation**: Client disconnects (`HttpContext.RequestAborted`) propagate through `HttpClient` directly to `AgyWorkerAgent`, immediately terminating the Linux `agy` process tree.
- **Secret Hygiene**: `appsettings.Development.json`, `docker/worker-data/`, and `docker/.env` are excluded via `.gitignore` and `.dockerignore`.

---

## 🧪 Development & Testing

```powershell
# Restore & build modern XML solution (.slnx)
dotnet build AgyApiProxy.slnx

# Run all 29 unit & integration tests
dotnet test AgyApiProxy.slnx --verbosity normal
```

### Project Structure

```text
AgyApiProxy/
├── AgyApiProxy.slnx
├── docker/
│   ├── Dockerfile.worker              # Multi-stage .NET 10 + Linux agy CLI image
│   ├── docker-compose.yml             # 3 isolated workers (acc1..3) + persistent volumes
│   └── appsettings.pool.example.json  # Ready-to-copy worker pool configuration
├── src/
│   ├── AgyApiProxy/
│   │   ├── Endpoints/                 # GeminiEndpoints, OpenAiEndpoints, SessionEndpoints, HealthEndpoints
│   │   ├── Middleware/                # ApiKeyAuthMiddleware (constant-time multi-header auth)
│   │   ├── Models/                    # AgyModels, GeminiModels, OpenAiModels, SessionModels
│   │   ├── Options/                   # AgyProxyOptions & AgyWorkerOptions
│   │   ├── Services/                  # AgyCliRunner (+IAgyCliRunner), HttpWorkerTransport (+IWorkerTransport),
│   │   │                              # LocalWorkerTransport, WorkerPoolManager, AgyErrorClassifier,
│   │   │                              # ConversationHistoryStore, AgyStreamParser, PromptBuilder, SessionStore
│   │   ├── wwwroot/                   # /chat UI (Image Gen/Edit + Pool Dashboard) & scalar-ai-widget.js
│   │   └── Program.cs                 # DI, OpenAPI, Scalar UI, CORS, Static /_generated mount
│   └── AgyWorkerAgent/
│       ├── AgyWorkerAgent.csproj      # Lightweight HTTP worker Minimal API (zero external NuGet deps)
│       └── Program.cs                 # /internal/health, /stream, /models, /conversations, /image
└── tests/AgyApiProxy.Tests/
    ├── AgyStreamParserTests.cs
    ├── PromptBuilderTests.cs
    ├── GeminiEndpointsTests.cs
    └── WorkerPoolFailoverTests.cs
```
