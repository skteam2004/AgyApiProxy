# AgyApiProxy

C# (.NET 10) HTTP/SSE proxy wrapper cho **Antigravity CLI (`agy`)**, tương thích trực tiếp với **Google AI Studio Gemini REST API** (`/v1beta` & `/v1`), **OpenAI-Compatible API**, và **Native Session API** — chạy ở chế độ an toàn chỉ chat text.

## Chạy nhanh

```powershell
cd f:\Project\AI\AgyApiProxy
dotnet run --project src\AgyApiProxy
```

Mặc định server lắng nghe tại `http://localhost:5000`.

- **AI Chat & Docs Assistant**: `http://localhost:5000/chat` *(chat trực tiếp qua `agy` + tự nạp OpenAPI spec để AI hướng dẫn cách dùng API)*
- **Tài liệu API tương tác (Scalar UI)**: `http://localhost:5000/scalar/v1` *(mở thẳng `http://localhost:5000/` sẽ tự chuyển hướng tới đây)*
- **OpenAPI JSON Spec**: `http://localhost:5000/openapi/v1.json`

## Cấu hình (`src/AgyApiProxy/appsettings.json`)

- `CliPath`: đường dẫn tới `agy` (mặc định `"agy"`).
- `DefaultModel`: model mặc định (mặc định `"gemini-4-hydrogen-medium"`).
- `ApiKeys`: danh sách mã bí mật bảo vệ proxy. Để rỗng `[]` để tắt kiểm tra auth khi chạy local dev. Khi có key, hỗ trợ cả `?key=`, header `x-goog-api-key`, `Authorization: Bearer`, và `X-API-Key`.
- `AllowedOrigins`: cấu hình CORS cho web frontend.
- `MaxConcurrentRequests` / `RequestTimeoutSeconds`: giới hạn số lệnh `agy` chạy đồng thời và thời gian chờ tối đa.

## Tích hợp với hệ thống đang dùng Google AI Studio Gemini API

Chỉ cần trỏ `baseUrl` về `http://localhost:5000` và dùng tên model từ `GET /v1beta/models` (ví dụ `gemini-4-hydrogen-medium`, `gemini-4-neon-high`, `gemini-4-carbon-medium`):

### JavaScript / TypeScript (`@google/genai`)
```ts
import { GoogleGenAI } from "@google/genai";

const ai = new GoogleGenAI({
  apiKey: "dev-key",
  httpOptions: { baseUrl: "http://localhost:5000" },
});

const res = await ai.models.generateContent({
  model: "gemini-4-hydrogen-medium",
  contents: "Xin chào!",
});
console.log(res.text);
```

### Danh sách Endpoint
- **Google AI Studio Gemini API**:
  - `GET /v1beta/models` · `GET /v1/models`
  - `GET /v1beta/models/{model}` · `GET /v1/models/{model}`
  - `POST /v1beta/models/{model}:generateContent`
  - `POST /v1beta/models/{model}:streamGenerateContent?alt=sse` (hoặc không `alt=sse` để nhận JSON array)
  - `POST /v1beta/models/{model}:countTokens`
- **OpenAI-Compatible API**:
  - `GET /v1beta/openai/models` · `GET /v1/models` (khi dùng `Authorization: Bearer`)
  - `POST /v1/chat/completions` · `POST /v1beta/openai/chat/completions`
- **Native Agy Session API**:
  - `POST /api/sessions` · `GET /api/sessions` · `DELETE /api/sessions/{sessionId}`
  - `POST /api/sessions/{sessionId}/chat` (tự giữ ngữ cảnh qua `agy --conversation`)
  - `POST /api/chat`
- **Health**:
  - `GET /health`

## Chạy kiểm thử

```powershell
dotnet test f:\Project\AI\AgyApiProxy\AgyApiProxy.sln
```
