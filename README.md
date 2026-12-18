# ⚡ AgyApiProxy

[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/)
[![Docker](https://img.shields.io/badge/Docker-Multi--Account-2496ED?style=flat-square&logo=docker&logoColor=white)](#chạy-nhiều-tài-khoản-bằng-docker)
[![Scalar Docs](https://img.shields.io/badge/Docs-Scalar-000000?style=flat-square)](https://scalar.com/)
[![Tests](https://img.shields.io/badge/Tests-29%20Passed-2ea44f?style=flat-square)](#build--test)

Proxy HTTP/SSE biến **Antigravity CLI (`agy`)** thành API chuẩn **OpenAI** và **Google Gemini**, hỗ trợ gom nhiều tài khoản `agy` chạy song song trong Docker, tự chuyển acc khi hết quota và có sẵn giao diện chat/tạo ảnh.

---

## Tính năng chính

- **Chuẩn OpenAI & Gemini:** Dùng trực tiếp với `@google/genai`, OpenAI SDK, VS Code hoặc `curl` (hỗ trợ SSE streaming và gửi ảnh).
- **Tạo & sửa ảnh (Image-to-Image):** Hỗ trợ `POST /v1/images/generations` (tạo mới hoặc sửa nối tiếp từ ảnh cũ/ảnh dán vào).
- **Chạy nhiều tài khoản bằng Docker:** Chia tải đều qua nhiều container (`acc1`, `acc2`, `acc3`), tự đổi container khác khi gặp lỗi quota `429` hoặc container tắt, và tự giữ lại ngữ cảnh hội thoại.
- **Bật/tắt nhanh chế độ Docker:** Chỉ cần đổi `"UseWorkerPool": true / false` trong config để chuyển giữa Docker và `agy` cài trên máy thật.
- **Giao diện có sẵn:** Mở `/` để dùng luôn **✨ AI Chat** (có tạo/sửa ảnh, xem trạng thái từng container) và tài liệu API **Scalar** (`/scalar/v1`).

---

## Sơ đồ hoạt động

```mermaid
flowchart LR
    Client["Client / App / /chat"] --> Proxy["AgyApiProxy (:5040)"]
    Proxy -->|"UseWorkerPool = false"| Local["agy trên máy thật"]
    Proxy -->|"UseWorkerPool = true"| W1["Docker acc1 (:5101)"]
    Proxy --> W2["Docker acc2 (:5102)"]
    Proxy --> W3["Docker acc3 (:5103)"]
```

---

## Chạy nhanh (1 tài khoản trên máy thật)

Yêu cầu: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) và `agy` CLI đã đăng nhập.

```powershell
git clone https://github.com/skteam2004/AgyApiProxy.git
cd AgyApiProxy
dotnet run --project src/AgyApiProxy
```

Mở trình duyệt tại **`http://localhost:5040`**:
- `/scalar/v1#ai-chat` — Trang chủ AI Chat kèm menu tài liệu API
- `/chat` — Giao diện chat toàn màn hình
- `/health` — Xem trạng thái server và danh sách worker

---

## Chạy nhiều tài khoản bằng Docker

**Bước 1: Build và chạy 3 container**
```powershell
docker compose -f docker/docker-compose.yml up -d --build
```

**Bước 2: Đăng nhập từng tài khoản Google vào từng container**
```powershell
docker exec -it agy-acc1 agy login --no-browser
docker exec -it agy-acc2 agy login --no-browser
docker exec -it agy-acc3 agy login --no-browser
```

**Bước 3: Khai báo worker vào `src/AgyApiProxy/appsettings.Development.json`** *(mẫu có sẵn tại `docker/appsettings.pool.example.json`)* rồi chạy `dotnet run --project src/AgyApiProxy`.

> Dữ liệu đăng nhập được lưu tại `docker/worker-data/` và file `appsettings.Development.json` đã được bỏ qua trong `.gitignore` nên không bị đẩy lên Git.

---

## Cấu hình chính (`AgyProxy` trong `appsettings.json`)

| Khóa cấu hình | Mặc định | Ý nghĩa |
| :--- | :--- | :--- |
| `ApiKeys` | `[]` | Danh sách API key bảo vệ proxy (để trống = tắt xác thực khi dev) |
| `DefaultModel` | `gemini-4-hydrogen-medium` | Model mặc định khi client không truyền |
| `UseWorkerPool` | `true` | `true`: dùng danh sách `Workers` Docker; `false`: chạy `agy` trên máy thật |
| `Workers` | `[]` | Danh sách container `{ Id, BaseUrl, ApiSecret, MaxConcurrentRequests, Enabled }` |
| `QuotaCooldownSeconds` | `120` | Thời gian tạm nghỉ (giây) khi 1 acc gặp lỗi quota `429` |
| `FallbackOnPinnedWorkerQuota` | `false` | `true`: tự nhảy sang container khác + bơm lại lịch sử khi acc cũ tắt/hết quota |

---

## Các API chính

| Nhóm | Endpoint | Công dụng |
| :--- | :--- | :--- |
| **OpenAI** | `POST /v1/chat/completions` | Chat text / Vision (`stream: true/false`) |
| **OpenAI** | `POST /v1/images/generations` | Tạo ảnh & sửa ảnh (`url`, `b64_json`, `images`, `source_image_url`) |
| **Gemini** | `POST /v1beta/models/{model}:generateContent` | Chat chuẩn Google AI Studio |
| **Gemini** | `POST /v1beta/models/{model}:streamGenerateContent?alt=sse` | Chat streaming chuẩn Gemini |
| **Session** | `POST /api/chat` · `/api/sessions` | Chat giữ phiên theo `--conversation` |
| **System** | `GET /health` | Kiểm tra trạng thái server & từng container worker |

---

## Build & Test

```powershell
dotnet build AgyApiProxy.slnx
dotnet test AgyApiProxy.slnx
```

### Cấu trúc thư mục

```text
AgyApiProxy/
├── AgyApiProxy.slnx
├── docker/                     # Dockerfile.worker, docker-compose.yml, config mẫu
├── src/
│   ├── AgyApiProxy/            # Proxy chính (Endpoints, Models, Options, Services, wwwroot)
│   └── AgyWorkerAgent/         # Web API siêu nhẹ chạy bên trong mỗi container Docker
└── tests/AgyApiProxy.Tests/    # 29 unit tests
```
