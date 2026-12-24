# ProviderHub

**English** | [فارسی](README.fa.md)

A native Windows desktop hub for managing AI API providers, their keys, the proxies and Cloudflare Workers that route them — and for testing which keys actually still work.

![ProviderHub dashboard](docs/screenshots/dashboard.png)

## Features

- **Dashboard** — live counts for providers, API keys, proxies, working and failed keys, plus the active route (proxy) and Cloudflare Workers.
- **Providers** — add OpenAI-compatible, Anthropic-compatible and custom REST providers; every provider keeps its own base URLs, models, notes and keys, with a dedicated detail page.
- **API keys** — bulk paste a list of keys (`BulkKeyParser`), automatic duplicates detection, per-key fingerprint, status and last test result; secrets are stored encrypted (DPAPI / Windows Credential Manager) and never written to logs.
- **Proxies** — HTTP and SOCKS proxies with authentication, duplicate detection, and an active-proxy quick switch.
- **Cloudflare Workers** — first-class proxy type: deploy and manage a Worker from inside the app instead of treating it as a plain proxy.
- **Proxy pools** — combine several proxies into a pool and pick a routing strategy (5 pool modes) for testing and requests.
- **Testing** — key and proxy testers with latency measurement, HTTP status capture, rate-limit parsing and an error classifier that turns a failure into a clear category.
- **Import / export** — import keys/proxies from text or file, export providers, keys and settings in several templates (`docs/01-Final-Architecture.md §12`).
- **Settings & About** — theme, language, data folder, auto-lock, log level, version information.
- **Solid foundations** — SQLite (WAL) storage, `Microsoft.Extensions.Hosting` DI, Serilog rolling logs, result-pattern error handling, a `SecretSanitizer` that redacts anything key-shaped before logging.

## Tech stack

| Layer | Technology |
| --- | --- |
| UI | WinUI 3 / Windows App SDK 2.4 (unpackaged, self-contained) + WinUIEx |
| Runtime | .NET 10, C# 13 |
| MVVM | CommunityToolkit.Mvvm, CommunityToolkit.WinUI Extensions / Controls |
| Data | Microsoft.Data.Sqlite (SQLite, WAL) |
| Logging | Serilog + rolling file sink |
| Security | Windows DPAPI (`ProtectedData`), Credential Manager P/Invoke, in-memory protection |

## Repository layout

```text
ProviderHub.slnx              Solution (App, Core, Infrastructure, Tests)
ProviderHub.App/              WinUI 3 head: views, view models, views of the shell
ProviderHub.Core/             Domain entities, value objects, abstractions, application services
ProviderHub.Infrastructure/   SQLite repositories, HTTP/proxy stack, secret storage, platform services
ProviderHub.Tests/            Test project (references Core + Infrastructure)
docs/01-Final-Architecture.md The frozen architecture specification (Persian)
docs/screenshots/             Preview images used in this README
```

## Build

Requirements: .NET 10 SDK on Windows (Windows 10 19041+). No Visual Studio workload is required for a command-line build.

```powershell
dotnet restore ProviderHub.slnx
dotnet publish ProviderHub.App/ProviderHub.App.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained true -o out
```

The published folder is self-contained (Windows App SDK included) and starts with `ProviderHub.App.exe`.

## Releases & CI

**Actions → Build & Release** restores, publishes the app on every push and pull request, and uploads `ProviderHub-win-x64.zip` as an artifact. Pushing a `v*` tag creates a GitHub Release with that ZIP attached:

```bash
git tag v1.0.0
git push origin v1.0.0
```

## License

No license file is included in this repository yet.
