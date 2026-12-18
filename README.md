<div align="center">

# ⚡ AgyApiProxy

**Drop-in Google AI Studio (Gemini) & OpenAI-Compatible HTTP/SSE Proxy for Antigravity CLI (`agy`)**

[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/)
[![ASP.NET Core](https://img.shields.io/badge/ASP.NET%20Core-Minimal%20API-512BD4?style=flat-square)](https://learn.microsoft.com/aspnet/core/)
[![Scalar](https://img.shields.io/badge/Docs-Scalar%20OpenAPI-000000?style=flat-square)](https://scalar.com/)
[![Tests](https://img.shields.io/badge/Tests-16%20Passed-2ea44f?style=flat-square)](#development--testing)

Expose your local **Antigravity CLI (`agy`)** over standard **Google AI Studio Gemini REST API**, **OpenAI Chat / Vision / Image Generation API**, and **Native Session API** — with built-in **Scalar API Docs**, an embedded **AI Docs Assistant**, and strict **chat-only sandboxing**.

[Quick Start](#-quick-start) · [API Reference](#-api-reference) · [Integration Examples](#-integration-examples) · [Configuration](#-configuration) · [Security](#-security--safety)

</div>

---

## ✨ Features

- **Google AI Studio Drop-in Compatibility (`/v1beta` & `/v1`)**
  - Supports `:generateContent`, `:streamGenerateContent` (`?alt=sse` and JSON array), `:countTokens`, and `GET /models`.
  - Uses your exact `agy` model IDs directly (dynamically discovered via `agy models`).
  - Supports `?key=`, `x-goog-api-key` header, and `Authorization: Bearer` authentication.
- **OpenAI-Compatible API (`/v1` & `/v1beta/openai`)**
  - `POST /v1/chat/completions` with non-streaming JSON and real-time SSE (`stream: true`).
  - **OpenAI Vision** (`image_url` base64 data URIs) & **Gemini `inlineData`** image attachments.
  - **Image Generation** (`POST /v1/images/generations`) supporting `b64_json` and `url` formats via `agy`'s `generate_image` tool.
- **Native Session & Antigravity History (`/api`)**
  - Persistent multi-turn conversations backed by `agy --conversation <id>` to maximize prompt caching.
  - Browse, resume, and clean saved Antigravity CLI conversations (`GET/DELETE /api/agy/conversations`).
- **Unlimited Prompt Length (`--input-format stream-json`)**
  - Pipes prompts via UTF-8 NDJSON over `stdin`, completely bypassing Windows' 32 KB command-line argument limit.
- **Built-in Scalar UI & Local AI Assistant**
  - Modern interactive OpenAPI docs at `/scalar/v1` with Vietnamese field descriptions.
  - Embedded **AI Docs Assistant** (`/chat`) directly inside Scalar with live OpenAPI context, right-side history sidebar (Antigravity + Local `localStorage`), and `Ctrl+V` image pasting.

---

## 🏗 Architecture

```mermaid
flowchart LR
    Client["Web App / SDK / VS Code\n(@google/genai · OpenAI SDK · HttpClient)"]
    Client -->|"HTTP / SSE\n?key= | x-goog-api-key | Bearer"| MW["ASP.NET Core Pipeline\n(CORS · Constant-Time Auth · Concurrency Gate)"]
    MW --> GEM["Gemini API\n/v1beta/models/{m}:generateContent\n:streamGenerateContent · :countTokens"]
    MW --> OAI["OpenAI API\n/v1/chat/completions\n/v1/images/generations"]
    MW --> NAT["Native Sessions\n/api/sessions · /api/chat\n/api/agy/conversations"]
    GEM --> Runner["AgyCliRunner\n(SemaphoreSlim · Timeout · Process Tree Kill)"]
    OAI --> Runner
    NAT --> Runner
    Runner -->|"UTF-8 NDJSON stdin\n--input-format stream-json"| AGY["agy CLI\n(Isolated sandbox-cwd · --sandbox)"]
    AGY -->|"NDJSON stdout"| Parser["AgyStreamParser\n(init · step_update · result)"]
    Parser -->|"Gemini SSE / OpenAI SSE / JSON"| Client
```

---

## 🚀 Quick Start

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- **Antigravity CLI (`agy`)** installed and authenticated on your machine (`agy --help` & `agy models` working)

### Run Locally

```powershell
git clone https://github.com/skteam2004/AgyApiProxy.git
cd AgyApiProxy
dotnet run --project src\AgyApiProxy
```

By default, the server starts at **`http://localhost:5000`** *(or `http://localhost:5040` depending on your IDE launch profile)*:

| URL | Description |
| :--- | :--- |
| `/` → `/scalar/v1` | Interactive **Scalar API Docs** with embedded **AI Docs Assistant** |
| `/chat` | Standalone **AI Chat & Docs Assistant** UI |
| `/openapi/v1.json` | OpenAPI 3.x JSON specification |
| `/health` | Health check (`agy` CLI availability & concurrency stats) |

> **Expose to LAN / VPS:** Run with `--urls http://0.0.0.0:5040` and configure `"ApiKeys"` before exposing outside localhost.

---

## ⚙️ Configuration

Edit `src/AgyApiProxy/appsettings.json` (or put local secrets in `src/AgyApiProxy/appsettings.Development.json`, which is gitignored):

```json
{
  "AgyProxy": {
    "CliPath": "agy",
    "DefaultModel": "gemini-4-hydrogen-medium",
    "AvailableModels": [
      "gemini-4-neon-high",
      "gemini-4-neon-medium",
      "gemini-4-carbon-medium",
      "gemini-4-hydrogen-medium",
      "gemini-4-hydrogen-low"
    ],
    "ApiKeys": [],
    "AllowedOrigins": ["*"],
    "SandboxWorkingDirectory": "sandbox-cwd",
    "MaxConcurrentRequests": 4,
    "RequestTimeoutSeconds": 120,
    "UseSandboxFlag": true,
    "ChatOnlySystemPrompt": "You are a helpful AI assistant. Respond with text only. Do not attempt to read/write files or execute shell commands."
  }
}
```

| Option | Default | Description |
| :--- | :--- | :--- |
| `CliPath` | `"agy"` | Path or executable name of Antigravity CLI |
| `DefaultModel` | `"gemini-4-hydrogen-medium"` | Fallback model when request omits `model` |
| `AvailableModels` | `[...]` | Fallback model list if `agy models` is unavailable |
| `ApiKeys` | `[]` | Secret keys protecting proxy endpoints. Leave empty `[]` to disable auth in local dev |
| `AllowedOrigins` | `["*"]` | CORS origins allowed to call this proxy |
| `SandboxWorkingDirectory` | `"sandbox-cwd"` | Isolated empty folder used as `agy` working directory |
| `MaxConcurrentRequests` | `4` | Maximum parallel `agy` CLI processes (`SemaphoreSlim`) |
| `RequestTimeoutSeconds` | `120` | Hard timeout per request (kills process tree on expiry/abort) |
| `UseSandboxFlag` | `true` | Passes `--sandbox` to `agy` CLI |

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
| `POST` | `/v1/images/generations` · `/v1beta/openai/images/generations` | Image generation (`b64_json` or `url`) |

### Native Sessions & Antigravity History
| Method | Endpoint | Description |
| :--- | :--- | :--- |
| `POST` | `/api/sessions` | Create a persistent session |
| `GET` | `/api/sessions` · `/api/sessions/{sessionId}` | List or inspect sessions |
| `DELETE` | `/api/sessions/{sessionId}` | Delete a session |
| `POST` | `/api/sessions/{sessionId}/chat` | Send message reusing `agy --conversation` |
| `POST` | `/api/chat` | Quick chat (optional `conversationId`, `images`, `stream`) |
| `GET` | `/api/agy/conversations` | List saved Antigravity CLI conversations |
| `DELETE` | `/api/agy/conversations/{conversationId}` | Clean a saved Antigravity CLI conversation |
| `GET` | `/health` | Public health & concurrency status |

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

### 3. Image Generation (`POST /v1/images/generations`)
```bash
curl -X POST http://localhost:5040/v1/images/generations \
  -H "Authorization: Bearer your-proxy-key" \
  -H "Content-Type: application/json" \
  -d '{
    "prompt": "Minimalist geometric fox logo on dark background",
    "size": "1024x1024",
    "response_format": "b64_json"
  }'
```

### 4. VS Code Custom Endpoint (`settings.json`)
```json
{
  "name": "Antigravity CLI",
  "vendor": "customendpoint",
  "apiKey": "your-proxy-key",
  "apiType": "chat-completions",
  "models": [
    {
      "id": "gemini-4-hydrogen-medium",
      "name": "Gemini 4 Hydrogen (Medium)",
      "url": "http://localhost:5040/v1/chat/completions",
      "toolCalling": false,
      "vision": true,
      "maxInputTokens": 128000,
      "maxOutputTokens": 16000
    }
  ]
}
```

---

## 🔒 Security & Safety

- **Chat-Only Isolation**: Never passes `--dangerously-skip-permissions`. Runs `agy` inside an isolated empty `sandbox-cwd` directory with `--sandbox` and `--disable-slash-commands`.
- **No Shell Injection**: Uses `ProcessStartInfo.ArgumentList` (`UseShellExecute = false`) and pipes prompts via UTF-8 `stdin`.
- **Constant-Time Auth**: API key validation uses `CryptographicOperations.FixedTimeEquals`.
- **Resource Protection**: Concurrency throttling (`SemaphoreSlim`), strict request timeouts, and automatic process-tree termination on client disconnect (`HttpContext.RequestAborted`).
- **Secret Hygiene**: Keep real keys in `appsettings.Development.json` (excluded via `.gitignore`).

---

## 🧪 Development & Testing

```powershell
# Build solution
dotnet build AgyApiProxy.sln

# Run all unit & integration tests (16 tests, mocked IAgyCliRunner)
dotnet test AgyApiProxy.sln --verbosity normal
```

### Project Structure

```text
AgyApiProxy/
├── src/AgyApiProxy/
│   ├── Endpoints/          # Gemini, OpenAI, Native Sessions, Health endpoints
│   ├── Middleware/         # Constant-time multi-header API key auth
│   ├── Models/             # OpenAPI-documented DTOs (Gemini, OpenAI, Native, Agy events)
│   ├── Options/            # Strongly-typed AgyProxyOptions
│   ├── Services/           # AgyCliRunner, AgyStreamParser, PromptBuilder, SessionStore
│   ├── wwwroot/            # Built-in /chat UI & Scalar Ask AI integration widget
│   └── Program.cs          # DI, OpenAPI, Scalar UI, CORS, middleware pipeline
└── tests/AgyApiProxy.Tests/
    ├── AgyStreamParserTests.cs
    ├── PromptBuilderTests.cs
    └── GeminiEndpointsTests.cs
```
