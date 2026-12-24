# Final ProviderHub Architecture

> نسخه: 1.0 (Final) | تاریخ: 2026-09-10 | وضعیت: Frozen (تأیید شده برای شروع توسعه)

---

## 1. Final Tech Stack

### 1.1 Core Stack
| لایه | تکنولوژی | نسخه | علت انتخاب |
|---|---|---|---|
| UI Framework | WinUI 3 (Windows App SDK) | 2.4.0 | پشتیبانی از Fluent Design، Windows 11، Touch، High DPI |
| Language | C# | 13.0 | با .NET 10 |
| Runtime | .NET | 10.0.103 | نسخه SDK پرتابل موجود در پیش‌نیازها |
| Target OS | Windows 11 | 10.0.22000+ | Target Platform MinVersion = 10.0.19041 |
| Packaging | Unpackaged + Self-Contained | - | بدون نیاز به نصب MSIX، اجرای مستقیم exe |

### 1.2 UI & MVVM
| پکیج | نسخه | کاربرد |
|---|---|---|
| `Microsoft.WindowsAppSDK` | 2.4.0 | هسته WinUI 3 |
| `Microsoft.Windows.SDK.BuildTools` | 10.0.28000.2705 | ابزارهای Build |
| `CommunityToolkit.Mvvm` | 8.4.2 | ObservableObject, RelayCommand, Messenger, Source Generators |
| `CommunityToolkit.WinUI.Extensions` | 8.2.251219 | Extensions, Behaviors, Controls |
| `WinUIEx` | 2.9.3 | Window Management, Splash Screen, Tray Icon |

### 1.3 Data & Persistence
| پکیج | نسخه | کاربرد |
|---|---|---|
| `Microsoft.Data.Sqlite` | 10.0.11 | دسترسی به SQLite (با Connection Pool) |
| `SQLitePCLRaw.core` | 2.1.12 | Provider پایه SQLite |
| `SQLitePCLRaw.lib.e_sqlite3` | 3.53.3 | کتابخانه بومی e_sqlite3 |
| WAL Mode | Built-in | Write-Ahead Logging برای Concurrency بالا |

### 1.4 Logging
| پکیج | نسخه | کاربرد |
|---|---|---|
| `Serilog` | 4.3.0 | هسته Logging |
| `Serilog.Extensions.Hosting` | 10.0.0 | یکپارچه‌سازی با Generic Host |
| `Serilog.Extensions.Logging` | 10.0.0 | Bridge به ILogger |
| `Serilog.Sinks.File` | 7.0.0 | Write به فایل (با Rolling Interval) |

### 1.5 Dependency Injection
| پکیج | نسخه | کاربرد |
|---|---|---|
| `Microsoft.Extensions.Hosting` | 10.0.11 | Generic Host + DI Container |
| `Microsoft.Extensions.Logging` | 10.0.11 | Abstraction Logging |
| `Microsoft.Extensions.Options` | 10.0.11 | Options Pattern |

### 1.6 Secure Storage (Built-in)
| متد | منبع | کاربرد |
|---|---|---|
| DPAPI (ProtectedData) | `System.Security.Cryptography` | Encrpytion در سطح User/Machine |
| SecureString + MemoryProtection | BCL | In-memory protection |
| Credential Write (AdvApi32) | P/Invoke به `advapi32.dll` | Windows Credential Manager |

### 1.7 HTTP & Networking
| تکنولوژی | منبع | کاربرد |
|---|---|---|
| `HttpClient` + `SocketsHttpHandler` | BCL (.NET 10) | HTTP Client با Connection Pool |
| `IWebProxy` Interface | BCL | Abstraction لایه Proxy |
| SOCKS Implementation | Custom (Internal) | پیاده‌سازی SOCKS4/SOCKS5 بر روی TCP |
| `System.Text.Json` | 10.0.1 | Serialization/Deserialization |

### 1.8 Testing
| پکیج | نسخه | کاربرد |
|---|---|---|
| `xUnit` / `NUnit` | انتخاب در Phase 1 | Unit Test Framework |
| `FlaUI.Core` | 5.0.0 | UI Automation Core |
| `FlaUI.UIA3` | 5.0.0 | UI Automation برای Win32/UWP/WinUI |
| `Moq` / `NSubstitute` | TBD در Phase 1 | Mocking Framework |

---

## 2. Final Project Structure

### 2.1 Solution Layout (4 Projects)
```
ProviderHub.sln
├── ProviderHub.App              (WinUI 3 Head — Packaged: No, Self-Contained: Yes)
├── ProviderHub.Core             (.NET 10 Class Library — Domain + Application)
├── ProviderHub.Infrastructure   (.NET 10 Class Library — Data + External Services)
└── ProviderHub.Tests            (.NET 10 Class Library — Unit + Integration Tests)
```

### 2.2 Project Dependency Graph
```
ProviderHub.App
    ├─> ProviderHub.Core
    └─> ProviderHub.Infrastructure

ProviderHub.Infrastructure
    └─> ProviderHub.Core

ProviderHub.Tests
    ├─> ProviderHub.Core
    └─> ProviderHub.Infrastructure
```

### 2.3 ProviderHub.App (UI Layer)
```
ProviderHub.App/
├── App.xaml / App.xaml.cs              # Application Entry + DI Container Setup
├── app.manifest                        # Unpackaged App Manifest (dpiAware, longPathAware)
├── MainWindow.xaml / MainWindow.xaml.cs # NavigationView + Frame
├── Themes/
│   ├── Generic.xaml                    # Theme Resources
│   ├── LightTheme.xaml
│   └── DarkTheme.xaml
├── Behaviors/                          # XAML Behaviors (Reusable)
├── Controls/                           # Custom UserControls
├── Converters/                         # IValueConverter / IMultiValueConverter
├── DataTemplates/                      # DataTemplate Selectors
├── Dialogs/                            # ContentDialog wrappers
├── Services/
│   ├── NavigationService.cs            # INavigationService impl
│   ├── DialogService.cs                # IDialogService impl
│   ├── ThemeService.cs                 # Theme switching
│   └── ClipboardService.cs             # Clipboard helpers
├── ViewModels/                         # Per-Page ViewModels (VMs)
│   ├── DashboardViewModel.cs
│   ├── ProvidersViewModel.cs
│   ├── ApiKeysViewModel.cs
│   ├── ProxiesViewModel.cs
│   ├── ProxyPoolsViewModel.cs
│   ├── TestCenterViewModel.cs
│   ├── TestHistoryViewModel.cs
│   ├── ImportViewModel.cs
│   ├── ExportViewModel.cs
│   ├── IntegrationsViewModel.cs
│   └── SettingsViewModel.cs
├── Views/                              # Per-Page XAML Pages
│   ├── DashboardPage.xaml
│   ├── ProvidersPage.xaml
│   ├── ApiKeysPage.xaml
│   ├── ProxiesPage.xaml
│   ├── ProxyPoolsPage.xaml
│   ├── TestCenterPage.xaml
│   ├── TestHistoryPage.xaml
│   ├── ImportPage.xaml
│   ├── ExportPage.xaml
│   ├── IntegrationsPage.xaml
│   └── SettingsPage.xaml
└── Assets/
    └── Icons/
```

### 2.4 ProviderHub.Core (Domain + Application Layer)
```
ProviderHub.Core/
├── Domain/
│   ├── Entities/
│   │   ├── Provider.cs
│   │   ├── ApiKey.cs
│   │   ├── Proxy.cs
│   │   ├── CloudflareWorker.cs
│   │   ├── ProxyPool.cs
│   │   ├── ProxyPoolMember.cs
│   │   ├── TestResult.cs
│   │   ├── TestHistoryEntry.cs
│   │   ├── ProviderAdapterType.cs
│   │   ├── ProxyType.cs
│   │   ├── ProxyPoolMode.cs
│   │   └── TestType.cs
│   ├── ValueObjects/
│   │   ├── Fingerprint.cs
│   │   ├── NormalizedUrl.cs
│   │   ├── LatencyMilliseconds.cs
│   │   ├── HttpStatusCode.cs
│   │   └── RateLimitInfo.cs
│   ├── Enums/
│   │   ├── TestStatus.cs
│   │   ├── ErrorCategory.cs
│   │   ├── ProxyAuthenticationMethod.cs
│   │   └── ExportFormat.cs
│   └── Exceptions/
│       ├── DuplicateEntityException.cs
│       ├── EntityNotFoundException.cs
│       ├── ProxyConnectionException.cs
│       ├── SecureStorageException.cs
│       └── ProviderTestException.cs
├── Application/
│   ├── Abstractions/
│   │   ├── Data/
│   │   │   ├── IUnitOfWork.cs
│   │   │   ├── IProviderRepository.cs
│   │   │   ├── IApiKeyRepository.cs
│   │   │   ├── IProxyRepository.cs
│   │   │   ├── ICloudflareWorkerRepository.cs
│   │   │   ├── IProxyPoolRepository.cs
│   │   │   └── ITestHistoryRepository.cs
│   │   ├── Security/
│   │   │   ├── ISecureStorageService.cs
│   │   │   ├── IFingerprintService.cs
│   │   │   └── ISecretSanitizer.cs
│   │   ├── Networking/
│   │   │   ├── IProxyConnectionFactory.cs
│   │   │   ├── IProxySelector.cs
│   │   │   ├── IHttpClientFactory.cs
│   │   │   └── IProxyHealthChecker.cs
│   │   ├── Testing/
│   │   │   ├── IProviderTester.cs
│   │   │   ├── IApiKeyTester.cs
│   │   │   ├── IProxyTester.cs
│   │   │   ├── ITestRunner.cs
│   │   │   ├── IErrorClassifier.cs
│   │   │   └── IModelDiscoveryService.cs
│   │   ├── Providers/
│   │   │   ├── IProviderAdapter.cs
│   │   │   ├── IProviderAdapterFactory.cs
│   │   │   ├── OpenAICompatibleAdapter.cs
│   │   │   ├── AnthropicCompatibleAdapter.cs
│   │   │   └── CustomRestAdapter.cs
│   │   ├── Integration/
│   │   │   ├── IImportAdapter.cs
│   │   │   ├── IExportAdapter.cs
│   │   │   ├── OmniRoute/
│   │   │   ├── NineRouter/
│   │   │   └── OpenCode/
│   │   └── UI/
│   │       ├── INavigationService.cs
│   │       ├── IDialogService.cs
│   │       └── IThemeService.cs
│   ├── DTOs/
│   │   ├── ProviderDtos.cs
│   │   ├── ApiKeyDtos.cs
│   │   ├── ProxyDtos.cs
│   │   ├── TestDtos.cs
│   │   └── ImportExportDtos.cs
│   ├── Services/                    # Application Services (Use Cases)
│   │   ├── ProviderManager.cs
│   │   ├── ApiKeyManager.cs
│   │   ├── ProxyManager.cs
│   │   ├── CloudflareManager.cs
│   │   ├── ProxyPoolManager.cs
│   │   ├── TestCoordinator.cs
│   │   ├── DuplicateDetector.cs
│   │   ├── ImportExportService.cs
│   │   └── GlobalProxyService.cs
│   ├── Validators/                  # Domain Rules
│   └── Specifications/              # Query Specifications
└── Shared/
    ├── GuardClause.cs
    ├── Result.cs                    # Functional Result<T> Pattern
    ├── PagedResult.cs
    └── Constants.cs
```

### 2.5 ProviderHub.Infrastructure (Infrastructure Layer)
```
ProviderHub.Infrastructure/
├── Data/
│   ├── AppDbContext.cs              # Not EF Core — Custom Connection Manager
│   ├── UnitOfWork.cs
│   ├── Migrations/
│   │   ├── IMigration.cs
│   │   ├── MigrationRunner.cs
│   │   ├── V001_InitialSchema.cs
│   │   ├── V002_AddCloudflareWorkers.cs
│   │   └── V003_AddTestHistoryIndexes.cs
│   ├── Repositories/
│   │   ├── ProviderRepository.cs
│   │   ├── ApiKeyRepository.cs
│   │   ├── ProxyRepository.cs
│   │   ├── CloudflareWorkerRepository.cs
│   │   ├── ProxyPoolRepository.cs
│   │   └── TestHistoryRepository.cs
│   └── SqliteConnectionFactory.cs  # WAL + Pooling Setup
├── Security/
│   ├── DpapiSecureStorageService.cs       # DPAPI User-Scope
│   ├── CredentialManagerStorage.cs        # advapi32 :: CredWrite/CredRead
│   ├── FingerprintService.cs              # SHA256 + Salt
│   ├── SecretSanitizer.cs                 # Redaction for Logs/Exceptions
│   └── ProtectedString.cs                 # SecureString Wrapper + In-Memory Enc
├── Networking/
│   ├── Proxy/
│   │   ├── HttpProxyHandler.cs
│   │   ├── HttpsProxyHandler.cs           # CONNECT Tunnel
│   │   ├── Socks4ProxyHandler.cs          # SOCKS4 + SOCKS4a
│   │   ├── Socks5ProxyHandler.cs          # SOCKS5 + Auth (UNAME/PASSWD)
│   │   ├── ProxyConnectionFactory.cs
│   │   ├── ProxySelector.cs               # Per-Request Priority Logic
│   │   ├── ProxyHealthChecker.cs          # ICMP/TCP Ping + HTTP Test
│   │   └── CloudflareProxyHandler.cs      # Worker URL + Auth Headers
│   ├── HttpClientFactory.cs               # Named + Typed Clients
│   └── ProxyPoolStrategies/
│       ├── IProxyPoolStrategy.cs
│       ├── SingleProxyStrategy.cs
│       ├── RoundRobinStrategy.cs
│       ├── FailoverStrategy.cs
│       ├── FastestStrategy.cs
│       └── RandomProxyStrategy.cs
├── Testing/
│   ├── ProviderTester.cs
│   ├── ApiKeyTester.cs
│   ├── ProxyTester.cs
│   ├── TestRunner.cs                     # Parallel Test Orchestrator
│   ├── ErrorClassifier.cs                # HTTP + Network -> ErrorCategory
│   ├── ModelDiscoveryService.cs
│   └── RateLimitParser.cs                # X-RateLimit-*, Retry-After, 429
├── Providers/
│   ├── ProviderAdapterFactory.cs
│   ├── OpenAICompatibleAdapter.cs        # /v1/models, /v1/chat/completions
│   ├── AnthropicCompatibleAdapter.cs     # /v1/messages
│   └── CustomRestAdapter.cs              # JSON Config-driven Endpoint
├── Integration/
│   ├── Import/
│   │   ├── OmniRouteImportAdapter.cs
│   │   ├── NineRouterImportAdapter.cs
│   │   └── OpenCodeImportAdapter.cs
│   ├── Export/
│   │   ├── OmniRouteExportAdapter.cs
│   │   ├── NineRouterExportAdapter.cs
│   │   └── OpenCodeExportAdapter.cs
│   └── Templates/
│       ├── OmniRouteConfigTemplate.cs
│       ├── NineRouterConfigTemplate.cs
│       └── OpenCodeConfigTemplate.cs
└── Logging/
    ├── LoggerEnricher.cs                 # Sanitized Enricher
    └── GlobalExceptionLogger.cs          # Unobserved, DispatcherUnhandled
```

### 2.6 ProviderHub.Tests
```
ProviderHub.Tests/
├── UnitTests/
│   ├── Domain/
│   ├── Application/
│   └── Infrastructure/
├── IntegrationTests/
│   ├── Data/                            # SQLite In-Memory
│   └── Networking/
└── UITests/
    └── FlaUITests.cs                    # In Phase 3+
```

---

## 3. Final Domain Model

### 3.1 Entity: Provider
```csharp
public class Provider
{
    public Guid Id { get; private set; }
    public string Name { get; private set; }              // e.g. "OpenRouter Free"
    public string DisplayName { get; private set; }
    public NormalizedUrl BaseUrl { get; private set; }    // Normalized Value Object
    public ProviderAdapterType AdapterType { get; private set; } // OpenAICompatible | AnthropicCompatible | CustomRest
    public string? CustomAdapterConfigJson { get; private set; } // For CustomRest
    public string? Description { get; private set; }
    public string? DefaultModelId { get; private set; }
    public int Priority { get; private set; }             // Sort order / Fallback priority
    public bool IsEnabled { get; private set; }
    public int MaxRequestsPerMinute { get; private set; } // Optional: Per-provider rate limit
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public Fingerprint Fingerprint { get; private set; }   // SHA256(Normalized BaseUrl)
    // Navigation (EF-less — Repository loads explicitly)
    public IReadOnlyList<ApiKey> ApiKeys { get; private set; } = new List<ApiKey>();
}
```
**Duplicate Rule**: `Fingerprint` — Two Providers are duplicate if `NormalizedUrl` matches after normalization.

### 3.2 Entity: ApiKey
```csharp
public class ApiKey
{
    public Guid Id { get; private set; }
    public Guid ProviderId { get; private set; }
    public string Label { get; private set; }              // e.g. "My Free Key #1"
    public ProtectedString Secret { get; private set; }    // In-Memory: SecureString + DPAPI Encrypted at Rest
    public Fingerprint Fingerprint { get; private set; }   // SHA256(prefix+secret+salt) — NEVER persisted in plain
    public string? StorageReference { get; private set; }  // DPAPI blob reference OR CredManager target name
    public SecureStorageBackend StorageBackend { get; private set; } // DpapiUser | CredentialManager
    public string? ModelOverride { get; private set; }
    public int? UsageLimit { get; private set; }           // Optional max uses
    public int UsageCount { get; private set; }
    public DateTimeOffset? ExpiresAt { get; private set; }
    public ApiKeyStatus Status { get; private set; }       // Active | Revoked | Expired | Depleted
    public DateTimeOffset? LastTestedAt { get; private set; }
    public TestStatus? LastTestStatus { get; private set; }
    public LatencyMilliseconds? LastLatency { get; private set; }
    public string? TagsCsv { get; private set; }           // "free,backup,primary"
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
}
```
**Duplicate Rule**: `Fingerprint` + `ProviderId` — Same key text under same provider = duplicate.

### 3.3 Entity: Proxy
```csharp
public class Proxy
{
    public Guid Id { get; private set; }
    public string Name { get; private set; }               // e.g. "Proxy A - DataCenter"
    public ProxyType Type { get; private set; }            // Http | Https | Socks4 | Socks5 | Cloudflare
    public string Host { get; private set; }
    public int Port { get; private set; }
    public ProxyAuthenticationMethod AuthMethod { get; private set; } // None | Basic
    public string? Username { get; private set; }
    public ProtectedString? Password { get; private set; } // DPAPI at Rest
    public string? StorageReference { get; private set; }
    public SecureStorageBackend PasswordStorageBackend { get; private set; }

    // Cloudflare-specific (NULL for non-Cloudflare)
    public Guid? CloudflareWorkerId { get; private set; }

    // Meta
    public string? CountryIso { get; private set; }        // "US", "DE", ...
    public bool IsEnabled { get; private set; }
    public int Priority { get; private set; }
    public DateTimeOffset? LastTestedAt { get; private set; }
    public TestStatus? LastTestStatus { get; private set; }
    public LatencyMilliseconds? LastLatency { get; private set; }
    public long? BandwidthLimitBytesPerSec { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    // Duplicate Key: Normalized Host:Port:Type:Username
    public Fingerprint Fingerprint { get; private set; }
}
```
**Duplicate Rule**: `Type + Host + Port + Username` combination (normalized hostname lowercase, strip protocol prefixes).

### 3.4 Entity: CloudflareWorker
```csharp
// Cloudflare is NOT a Proxy. It's a dedicated first-class entity.
public class CloudflareWorker
{
    public Guid Id { get; private set; }
    public string Name { get; private set; }               // e.g. "Worker EU-1"
    public string WorkerUrl { get; private set; }          // https://*.workers.dev OR custom domain
    public ProtectedString? AuthToken { get; private set; } // Cloudflare API Token (optional: for mgmt)
    public ProtectedString? WorkerSecret { get; private set; } // Proxy-Authorization for Worker
    public string? StorageReference { get; private set; }
    public SecureStorageBackend TokenStorageBackend { get; private set; }

    // Future-extensible fields:
    public string? AccountId { get; private set; }         // For Cloudflare API mgmt
    public string? ZoneId { get; private set; }
    public string? WorkerScriptName { get; private set; }
    public int? HealthCheckIntervalSeconds { get; private set; }
    public string? ExpectedHealthCheckResponse { get; private set; }
    public int? MaxConcurrentConnections { get; private set; }
    public WorkerRoutingMode RoutingMode { get; private set; } // DirectWorker | SmartRouting | LoadBalanced
    public DateTimeOffset? LastHealthCheckAt { get; private set; }
    public TestStatus? LastHealthStatus { get; private set; }
    public LatencyMilliseconds? LastHealthLatency { get; private set; }
    public bool IsEnabled { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
}
```

### 3.5 Entity: ProxyPool
```csharp
public class ProxyPool
{
    public Guid Id { get; private set; }
    public string Name { get; private set; }
    public string? Description { get; private set; }
    public ProxyPoolMode Mode { get; private set; }        // Single | RoundRobin | Failover | Fastest | Random
    public bool IsDefaultPool { get; private set; }        // Only one can be true

    // Failover settings:
    public int? FailoverTimeoutMs { get; private set; }
    public int? FailoverMaxRetries { get; private set; }

    // Fastest settings:
    public int? FastestRefreshIntervalSec { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public IReadOnlyList<ProxyPoolMember> Members { get; private set; } = new List<ProxyPoolMember>();
}

public class ProxyPoolMember
{
    public Guid ProxyPoolId { get; private set; }
    public Guid ProxyId { get; private set; }
    public int MemberOrder { get; private set; }           // For Single (1 active) / Failover (priority order)
    public int Weight { get; private set; } = 1;           // For Random weighted
    public bool IsActiveMember { get; private set; }       // For Single mode
}
```

### 3.6 Entity: TestResult + TestHistoryEntry
```csharp
public class TestResult
{
    public TestType TestType { get; init; }                // Provider | ApiKey | Proxy | ModelDiscovery
    public TestStatus Status { get; init; }                // Success | Warning | Failed | Skipped | TimedOut
    public ErrorCategory? ErrorCategory { get; init; }     // If failed
    public string? ErrorMessage { get; init; }             // Sanitized — NO secrets
    public LatencyMilliseconds Latency { get; init; }
    public HttpStatusCode? HttpStatus { get; init; }
    public RateLimitInfo? RateLimits { get; init; }
    public IReadOnlyList<string>? DiscoveredModels { get; init; }
    public int? AvailableModelsCount { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset FinishedAt { get; init; }
    public Dictionary<string, string>? Metadata { get; init; } // sanitized headers etc.
}

public class TestHistoryEntry
{
    public long Id { get; private set; }                   // Auto-increment bigint
    public Guid? ProviderId { get; private set; }
    public Guid? ApiKeyId { get; private set; }
    public Guid? ProxyId { get; private set; }
    public Guid? CloudflareWorkerId { get; private set; }
    public TestType TestType { get; private set; }
    public TestStatus Status { get; private set; }
    public ErrorCategory? ErrorCategory { get; private set; }
    public string? SanitizedErrorMessage { get; private set; } // MUST be sanitized
    public int LatencyMs { get; private set; }
    public int? HttpResponseCode { get; private set; }
    public int? RateLimitRemaining { get; private set; }
    public int? RateLimitResetSec { get; private set; }
    public int? DiscoveredModelCount { get; private set; }
    // NOTE: NO raw response body, NO auth headers, NO secrets EVER stored
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset FinishedAt { get; private set; }
}
```

### 3.7 Settings Entity (Global App Settings)
```csharp
public class AppSettings
{
    // Active Proxy Scope:
    public ProxyScope ActiveProxyScope { get; private set; } // Global | PerProvider | ProxyPool | Direct
    public Guid? ActiveGlobalProxyId { get; private set; }
    public Guid? ActiveDefaultProxyPoolId { get; private set; }

    // UI:
    public ThemeMode ThemeMode { get; private set; }      // Light | Dark | System
    public double WindowWidth { get; private set; }
    public double WindowHeight { get; private set; }

    // Testing:
    public int TestTimeoutSeconds { get; private set; } = 30;
    public int MaxParallelTests { get; private set; } = 10;

    // Security:
    public SecureStorageBackend DefaultStorageBackend { get; private set; } = DpapiUser;
    public int AutoLockSeconds { get; private set; } = 300;
}
```

---

## 4. Final Database Schema

### 4.1 SQLite Configuration
```
Filename: %AppData%\ProviderHub\providerhub.db
Journal Mode: WAL (Write-Ahead Logging)  —  PRAGMA journal_mode=WAL;
Synchronous Mode: NORMAL                  —  PRAGMA synchronous=NORMAL;
Cache Size: -20000 (20MB)                 —  PRAGMA cache_size=-20000;
Foreign Keys: ON                          —  PRAGMA foreign_keys=ON;
Temp Store: MEMORY                        —  PRAGMA temp_store=MEMORY;
Page Size: 4096
Auto Vacuum: FULL
```

### 4.2 Tables
```sql
-- =================== Providers ===================
CREATE TABLE IF NOT EXISTS Providers (
    Id                  TEXT NOT NULL PRIMARY KEY,          -- Guid as TEXT (UUID)
    Name                TEXT NOT NULL,
    DisplayName         TEXT NOT NULL,
    BaseUrl             TEXT NOT NULL,
    NormalizedBaseUrl   TEXT NOT NULL,                      -- For duplicate detect
    AdapterType         INTEGER NOT NULL,                   -- enum: 0=OpenAICompatible,...
    CustomAdapterConfig TEXT NULL,                          -- JSON
    Description         TEXT NULL,
    DefaultModelId      TEXT NULL,
    Priority            INTEGER NOT NULL DEFAULT 0,
    IsEnabled           INTEGER NOT NULL DEFAULT 1,         -- bool
    MaxRequestsPerMinute INTEGER NULL,
    Fingerprint         TEXT NOT NULL UNIQUE,               -- SHA256(NormalizedBaseUrl)
    CreatedAt           TEXT NOT NULL,                      -- DateTimeOffset ISO8601
    UpdatedAt           TEXT NOT NULL,
    UNIQUE(NormalizedBaseUrl)
);
CREATE INDEX IF NOT EXISTS IX_Providers_IsEnabled ON Providers(IsEnabled);
CREATE INDEX IF NOT EXISTS IX_Providers_AdapterType ON Providers(AdapterType);

-- =================== ApiKeys ===================
CREATE TABLE IF NOT EXISTS ApiKeys (
    Id                  TEXT NOT NULL PRIMARY KEY,
    ProviderId          TEXT NOT NULL,
    Label               TEXT NOT NULL,
    -- NOTE: NO plaintext secret column
    StorageReference    TEXT NULL,                          -- DPAPI blob path OR CredMgr target
    StorageBackend      INTEGER NOT NULL DEFAULT 1,         -- 1=DpapiUser,2=CredManager
    Fingerprint         TEXT NOT NULL,                      -- SHA256 of secret (with salt)
    ModelOverride       TEXT NULL,
    UsageLimit          INTEGER NULL,
    UsageCount          INTEGER NOT NULL DEFAULT 0,
    ExpiresAt           TEXT NULL,
    Status              INTEGER NOT NULL DEFAULT 0,         -- 0=Active,1=Revoked,2=Expired,3=Depleted
    LastTestedAt        TEXT NULL,
    LastTestStatus      INTEGER NULL,
    LastLatencyMs       INTEGER NULL,
    TagsCsv             TEXT NULL,
    CreatedAt           TEXT NOT NULL,
    UpdatedAt           TEXT NOT NULL,
    FOREIGN KEY (ProviderId) REFERENCES Providers(Id) ON DELETE CASCADE,
    UNIQUE(ProviderId, Fingerprint)
);
CREATE INDEX IF NOT EXISTS IX_ApiKeys_ProviderId ON ApiKeys(ProviderId);
CREATE INDEX IF NOT EXISTS IX_ApiKeys_Status ON ApiKeys(Status);

-- =================== CloudflareWorkers ===================
-- FIRST-CLASS TABLE. NOT part of Proxies table.
CREATE TABLE IF NOT EXISTS CloudflareWorkers (
    Id                  TEXT NOT NULL PRIMARY KEY,
    Name                TEXT NOT NULL,
    WorkerUrl           TEXT NOT NULL,
    -- NOTE: NO plaintext token column
    TokenStorageReference TEXT NULL,
    TokenStorageBackend INTEGER NOT NULL DEFAULT 1,
    AccountId           TEXT NULL,
    ZoneId              TEXT NULL,
    WorkerScriptName    TEXT NULL,
    HealthCheckIntervalSec INTEGER NULL DEFAULT 60,
    ExpectedHealthResponse TEXT NULL,
    MaxConcurrentConn   INTEGER NULL,
    RoutingMode         INTEGER NOT NULL DEFAULT 0,         -- 0=DirectWorker,1=SmartRouting,2=LoadBalanced
    LastHealthCheckAt   TEXT NULL,
    LastHealthStatus    INTEGER NULL,
    LastHealthLatencyMs INTEGER NULL,
    IsEnabled           INTEGER NOT NULL DEFAULT 1,
    CreatedAt           TEXT NOT NULL,
    UpdatedAt           TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_CloudflareWorkers_IsEnabled ON CloudflareWorkers(IsEnabled);

-- =================== Proxies ===================
CREATE TABLE IF NOT EXISTS Proxies (
    Id                  TEXT NOT NULL PRIMARY KEY,
    Name                TEXT NOT NULL,
    ProxyType           INTEGER NOT NULL,                   -- 0=Http,1=Https,2=Socks4,3=Socks5,4=Cloudflare
    Host                TEXT NOT NULL,
    Port                INTEGER NOT NULL,
    AuthMethod          INTEGER NOT NULL DEFAULT 0,         -- 0=None, 1=Basic
    Username            TEXT NULL,
    -- NOTE: NO plaintext password column
    PasswordStorageReference TEXT NULL,
    PasswordStorageBackend INTEGER NOT NULL DEFAULT 1,
    CloudflareWorkerId  TEXT NULL,                          -- FK -> CloudflareWorkers (only if ProxyType=Cloudflare)
    CountryIso          TEXT NULL,
    IsEnabled           INTEGER NOT NULL DEFAULT 1,
    Priority            INTEGER NOT NULL DEFAULT 0,
    LastTestedAt        TEXT NULL,
    LastTestStatus      INTEGER NULL,
    LastLatencyMs       INTEGER NULL,
    BandwidthLimitBps   INTEGER NULL,
    Fingerprint         TEXT NOT NULL,
    CreatedAt           TEXT NOT NULL,
    UpdatedAt           TEXT NOT NULL,
    FOREIGN KEY (CloudflareWorkerId) REFERENCES CloudflareWorkers(Id) ON DELETE SET NULL,
    UNIQUE(ProxyType, Host, Port, Username)
);
CREATE INDEX IF NOT EXISTS IX_Proxies_Type ON Proxies(ProxyType);
CREATE INDEX IF NOT EXISTS IX_Proxies_IsEnabled ON Proxies(IsEnabled);
CREATE INDEX IF NOT EXISTS IX_Proxies_CloudflareWorkerId ON Proxies(CloudflareWorkerId);

-- =================== ProxyPools ===================
CREATE TABLE IF NOT EXISTS ProxyPools (
    Id                  TEXT NOT NULL PRIMARY KEY,
    Name                TEXT NOT NULL,
    Description         TEXT NULL,
    PoolMode            INTEGER NOT NULL,                   -- 0=Single,1=RoundRobin,2=Failover,3=Fastest,4=Random
    IsDefaultPool       INTEGER NOT NULL DEFAULT 0,
    FailoverTimeoutMs   INTEGER NULL DEFAULT 5000,
    FailoverMaxRetries  INTEGER NULL DEFAULT 3,
    FastestRefreshIntervalSec INTEGER NULL DEFAULT 300,
    CreatedAt           TEXT NOT NULL,
    UpdatedAt           TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS UX_ProxyPools_IsDefaultPool
    ON ProxyPools(IsDefaultPool) WHERE IsDefaultPool = 1;

-- =================== ProxyPoolMembers ===================
CREATE TABLE IF NOT EXISTS ProxyPoolMembers (
    ProxyPoolId         TEXT NOT NULL,
    ProxyId             TEXT NOT NULL,
    MemberOrder         INTEGER NOT NULL DEFAULT 0,
    Weight              INTEGER NOT NULL DEFAULT 1,
    IsActiveMember      INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (ProxyPoolId, ProxyId),
    FOREIGN KEY (ProxyPoolId) REFERENCES ProxyPools(Id) ON DELETE CASCADE,
    FOREIGN KEY (ProxyId) REFERENCES Proxies(Id) ON DELETE CASCADE
);

-- =================== TestHistory ===================
-- Purgeable: oldest N rows on size threshold. NO secrets ever.
CREATE TABLE IF NOT EXISTS TestHistory (
    Id                  INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
    ProviderId          TEXT NULL,
    ApiKeyId            TEXT NULL,
    ProxyId             TEXT NULL,
    CloudflareWorkerId  TEXT NULL,
    TestType            INTEGER NOT NULL,
    Status              INTEGER NOT NULL,
    ErrorCategory       INTEGER NULL,
    SanitizedErrorMessage TEXT NULL,                       -- MUST pass through SecretSanitizer
    LatencyMs           INTEGER NOT NULL,
    HttpResponseCode    INTEGER NULL,
    RateLimitRemaining  INTEGER NULL,
    RateLimitResetSec   INTEGER NULL,
    DiscoveredModelCount INTEGER NULL,
    StartedAt           TEXT NOT NULL,
    FinishedAt          TEXT NOT NULL,
    FOREIGN KEY (ProviderId) REFERENCES Providers(Id) ON DELETE SET NULL,
    FOREIGN KEY (ApiKeyId) REFERENCES ApiKeys(Id) ON DELETE SET NULL,
    FOREIGN KEY (ProxyId) REFERENCES Proxies(Id) ON DELETE SET NULL,
    FOREIGN KEY (CloudflareWorkerId) REFERENCES CloudflareWorkers(Id) ON DELETE SET NULL
);
CREATE INDEX IF NOT EXISTS IX_TestHistory_StartedAt ON TestHistory(StartedAt DESC);
CREATE INDEX IF NOT EXISTS IX_TestHistory_ApiKeyId ON TestHistory(ApiKeyId);
CREATE INDEX IF NOT EXISTS IX_TestHistory_ProviderId ON TestHistory(ProviderId);
CREATE INDEX IF NOT EXISTS IX_TestHistory_Type_Status ON TestHistory(TestType, Status);

-- =================== AppSettings ===================
-- Single row table (Id = 1)
CREATE TABLE IF NOT EXISTS AppSettings (
    Id                  INTEGER NOT NULL PRIMARY KEY CHECK (Id = 1),
    ActiveProxyScope    INTEGER NOT NULL DEFAULT 0,        -- 0=Global,1=PerProvider,2=ProxyPool,3=Direct
    ActiveGlobalProxyId TEXT NULL,
    ActiveDefaultProxyPoolId TEXT NULL,
    ThemeMode           INTEGER NOT NULL DEFAULT 2,        -- 0=Light,1=Dark,2=System
    WindowWidth         REAL NOT NULL DEFAULT 1280,
    WindowHeight        REAL NOT NULL DEFAULT 800,
    TestTimeoutSeconds  INTEGER NOT NULL DEFAULT 30,
    MaxParallelTests    INTEGER NOT NULL DEFAULT 10,
    DefaultStorageBackend INTEGER NOT NULL DEFAULT 1,
    AutoLockSeconds     INTEGER NOT NULL DEFAULT 300,
    FOREIGN KEY (ActiveGlobalProxyId) REFERENCES Proxies(Id) ON DELETE SET NULL,
    FOREIGN KEY (ActiveDefaultProxyPoolId) REFERENCES ProxyPools(Id) ON DELETE SET NULL
);

-- =================== SchemaVersion (Migrations) ===================
CREATE TABLE IF NOT EXISTS SchemaVersion (
    Version             INTEGER NOT NULL PRIMARY KEY,
    AppliedAt           TEXT NOT NULL,
    Description         TEXT NOT NULL
);
```

### 4.3 Migration Strategy
- Migration Runner: `MigrationRunner.cs` — Reads all `IMigration` implementations in order, checks `SchemaVersion`, applies missing ones inside transaction.
- First run: inserts Id=1 default into `AppSettings`.

---

## 5. Provider Architecture

### 5.1 Provider Adapter Interface
```csharp
public interface IProviderAdapter
{
    ProviderAdapterType AdapterType { get; }
    Task<Result<string>> BuildTestEndpointAsync(Provider provider, CancellationToken ct);
    Task<Result<HttpRequestMessage>> CreateTestRequestAsync(
        Provider provider, string apiKeySecret, CancellationToken ct);
    Task<Result<TestResult>> ParseTestResponseAsync(
        HttpResponseMessage response, CancellationToken ct);
    Task<Result<IReadOnlyList<string>>> DiscoverModelsAsync(
        Provider provider, string apiKeySecret, CancellationToken ct);
}
```

### 5.2 Three Built-in Adapters

#### A. OpenAICompatibleAdapter
- Default endpoints: `{BaseUrl}/v1/models` (discovery), `{BaseUrl}/v1/chat/completions` (test)
- Auth: `Authorization: Bearer {key}`
- Test payload: minimal chat completion request (e.g. `"Hi"`)
- Error parsing: standard OpenAI error JSON format

#### B. AnthropicCompatibleAdapter
- Default endpoints: `{BaseUrl}/v1/messages`
- Auth: `x-api-key: {key}` + `anthropic-version: 2023-06-01`
- Test payload: minimal messages request

#### C. CustomRestAdapter
- Config-driven via `CustomAdapterConfigJson`:
```json
{
  "testEndpoint": "/v1/ping",
  "testMethod": "POST",
  "testBody": { "model": "default", "prompt": "hi" },
  "authHeaderName": "Authorization",
  "authPrefix": "Bearer ",
  "modelDiscoveryEndpoint": "/v1/models",
  "successHttpCodes": [200, 201],
  "modelsJsonPath": "$.data[*].id"
}
```

### 5.3 Adapter Factory + Extensibility
```csharp
// Future adapters registered via DI:
// services.AddKeyedSingleton<IProviderAdapter, GroqAdapter>("groq");
public interface IProviderAdapterFactory
{
    IProviderAdapter GetAdapter(ProviderAdapterType type);
    IProviderAdapter GetCustomAdapter(string configJson); // for CustomRest
}
```

---

## 6. API Key Architecture

### 6.1 Secret Storage Backends

| Backend | چیست | مناسب‌تر برای | علت |
|---|---|---|---|
| **DPAPI — User Scope** | `ProtectedData.Protect(..., DataProtectionScope.CurrentUser)` | API Key, Proxy Password | ساده، بدون نیاز به UI، user-bound، per-machine |
| **Windows Credential Manager** | `advapi32.dll :: CredWriteW(target=ProviderHub:key:...)` | Cloudflare Token, High-value secrets | قابل Backup توسط Windows، UI مدیریت در Control Panel، expiration policy |

### 6.2 Storage Decision Matrix
| حساسیت | مثال | پیشنهاد Storage |
|---|---|---|
| بالا (Cloudflare Account API Token) | Cloudflare AuthToken | Credential Manager — Target: `ProviderHub:Cloudflare:{Id}` |
| بالا (Secret) | Cloudflare Worker Secret | Credential Manager — Target: `ProviderHub:WorkerSecret:{Id}` |
| متوسط (Free API Key) | 1000 عدد Free Key | DPAPI User Scope — Blob in `%AppData%\ProviderHub\secrets\*.dpapi` + Reference in DB `StorageReference` |
| متوسط (Proxy Password) | 50 عدد Proxy Pass | DPAPI User Scope — Blob in `%AppData%\ProviderHub\secrets\*.dpapi` |

### 6.3 In-Memory Protection
```csharp
// ProtectedString wraps SecureString + uses DPAPI in-memory byte protection
// for extra safety when passing across layers.
public sealed class ProtectedString : IDisposable
{
    // Only exposes plaintext via:
    public Task<T> WithSecretAsync<T>(Func<string, Task<T>> action);
    // NEVER: public string Reveal() { ... }
}
```

### 6.4 Fingerprint Schema
```csharp
// Fingerprint = HEX(SHA256("providerhub:v1:keysalt:" + plainSecretBytes))
// Stored in ApiKeys.Fingerprint; used ONLY for duplicate detection.
// NOT reversible. Storage: CHAR(64) hex string.
```

### 6.5 Key Scalability (1000 Keys)
- List UI: Virtualized `ListView` with incremental loading (100 per page)
- DB index: `IX_ApiKeys_ProviderId` + `IX_ApiKeys_Status`
- Loading secrets into memory: **Lazy Load** — Only decrypt when user clicks `Edit` / `Reveal` / or Test requires it.

---

## 7. Proxy Architecture

### 7.1 ProxyType Enum
```csharp
public enum ProxyType
{
    Http = 0,       // Plain HTTP proxy (forward)
    Https = 1,      // HTTP CONNECT tunnel proxy (for HTTPS destinations)
    Socks4 = 2,     // SOCKS4 + SOCKS4a (resolve on proxy)
    Socks5 = 3,     // SOCKS5 w/ optional USERNAME/PASSWORD auth
    Cloudflare = 4  // Delegates to CloudflareWorker
}
```

### 7.2 Implementation Layers
```
HttpClient
  └─> SocketsHttpHandler
        ├─> AutomaticDecompression = All
        ├─> PooledConnectionLifetime = 5 min
        └─> Proxy = ProxySelector.GetProxyForRequest(request)
              └─> IProxyConnectionFactory.BuildHandler(proxy)
                    ├─► HttpProxyHandler     (WebProxy + NetworkCredential)
                    ├─► HttpsProxyHandler    (WebProxy — CONNECT auto by SocketsHttpHandler)
                    ├─► Socks4ProxyHandler   (Custom IWebProxy over TcpClient)
                    ├─► Socks5ProxyHandler   (Custom IWebProxy over TcpClient + auth)
                    └─► CloudflareProxyHandler (WebProxy = null — modifies request:
                                                sets Host = WorkerUrl,
                                                adds Proxy-Authorization = Bearer WorkerSecret,
                                                adds cf-worker header)
```

### 7.3 Active Proxy Resolution (Priority Chain)
For every outgoing test request:

```
Priority 1 (Highest):  Per-Provider Proxy (if Provider has explicit proxy assigned)
Priority 2:            Proxy Pool Mode enabled + resolved proxy for this call
Priority 3 (Global):   AppSettings.ActiveGlobalProxyId
Priority 4 (Fallback): AppSettings.ActiveDefaultProxyPoolId
Priority 0 (Lowest):   Direct Connection (null proxy)
```

Global settings stored in `AppSettings`:
- `ActiveProxyScope` forces scope: `Global` → only uses global; ignores Per-Provider etc.
- UI exposes **Active Proxy Quick Select** in TitleBar (dropdown: Proxy A / Proxy B / Proxy C / Direct / Use Pool)

### 7.4 UI: Quick Switch
- **TitleBar ComboBox** → sets `ActiveGlobalProxyId` + fires `ProxyChanged` via Messenger.
- All active `HttpClient` instances are rebuilt via `HttpClientFactory` on change (name-based client invalidation).
- Visual indicator: Green 🟢 = Last test succeeded, Yellow 🟡 = Untested, Red 🔴 = Failed last time.

### 7.5 Duplicate Detection
- Normalize: `Type + Host.ToLowerInvariant() + Port + (Username?? "")`
- Cloudflare Proxy-type proxy: Fingerprint = `CloudflareWorkerId` (one Proxy per Worker max)

---

## 8. Cloudflare Architecture

### 8.1 Why Cloudflare is First-Class (NOT just another Proxy Type)
Cloudflare in ProviderHub serves a **dual role**:

1. **As a Proxy Endpoint** — A Cloudflare Worker can act as a forwarding proxy for outbound API calls (Worker script forwards request to upstream Provider, with auth, then returns response). This IS proxy-like, but requires Worker-specific metadata, health endpoints, routing modes.

2. **As a Management Target** — Future features (Worker deploy, route management, KV binding, environment variable injection, multi-worker orchestration, health dashboards) are COMPLETELY outside the Proxy model.

Therefore:
- CloudflareWorker = **Separate aggregate root** (has its own Repository, its own UI Tab, its own Testing submenu, its own Health subsystem).
- Proxy of `ProxyType.Cloudflare` = just a lightweight link row pointing to a CloudflareWorker. Multiple Proxy rows can theoretically share one Worker (e.g., different names/tags for the same worker in different pools).

### 8.2 Cloudflare vs HTTP/SOCKS Proxy
| جنبه | HTTP/SOCKS Proxy | Cloudflare Worker |
|---|---|---|
| عملکرد | Layer 4/5 tunnel | Layer 7 Reverse-Forward Proxy |
| نحوه اتصال | CONNECT / SOCKS Greeting | HTTPS request TO Worker URL |
| احراز هویت | Basic / UNAME+PASSWD | Worker secret as `Proxy-Authorization` + Cloudflare API token (for mgmt) |
| Health Check | TCP Ping / HTTP Echo | `/health` endpoint on Worker with expected response |
| آدرس‌دهی | Host:Port ثابت | Dynamic Worker URL (*.workers.dev / custom domain) |
| قابلیت‌های آینده | N/A | Deploy script, KV, Durable Objects, Routes, Load Balancing, Analytics |
| ذخیره اطلاعات | Proxies Table | CloudflareWorkers Table + Proxies(CloudflareWorkerId) |

### 8.3 Cloudflare Proxy Handler (HTTP Stack)
```
When ProxyType == Cloudflare:
  1. Look up CloudflareWorker by Proxy.CloudflareWorkerId
  2. Do NOT set SocketsHttpHandler.Proxy (use null / direct)
  3. Rewrite request:
     - original request URI: https://api.openai.com/v1/chat/completions
     - becomes: POST {WorkerUrl}/forward
     - Header cf-upstream = original host
     - Header cf-upstream-url = original full URL (base64 or plain)
     - Header Proxy-Authorization = Bearer {WorkerSecret}
  4. Response returned as-is (Worker forwards headers+body+status)
```

### 8.4 Cloudflare Future Extensibility Hooks
- `ICloudflareWorkerDeployer` — Deploy via Cloudflare API (Phase 3+)
- `ICloudflareAnalyticsReader` — Fetch requests/errors from Cloudflare GraphQL API
- `ICloudflareHealthMonitor` — Background Service doing periodic health checks
- CloudflareWorker Domain Events (Messenger): `WorkerHealthChanged`, `WorkerDeployed`

---

## 9. Proxy Pool Architecture

### 9.1 Five Pool Modes
| Mode | رفتار | فیلدهای موردنیاز در Members |
|---|---|---|
| **Single** | فقط `IsActiveMember=true` را استفاده کن؛ بقیه را نادیده بگیر | `IsActiveMember` (فقط یکی true) |
| **RoundRobin** | ترتیبی member بعدی را انتخاب کن؛ atomic counter | `MemberOrder` |
| **Failover** | اول highest priority (MemberOrder کمترین)؛ اگر fail شد، بعدی؛ تا زمانی که یکی موفق شود | `MemberOrder` + Pool-level `FailoverTimeoutMs`, `FailoverMaxRetries` |
| **Fastest** | ابتدا یک بار هر `FastestRefreshIntervalSec` همگی را latency بسنج؛ بعدی‌ها کمترین lat را انتخاب کن | periodic probe + cached latencies |
| **Random** | توزیع تصادفی وزن‌دار بر اساس `Weight` | `Weight` (default 1) |

### 9.2 Strategy Pattern
```csharp
public interface IProxyPoolStrategy
{
    ProxyPoolMode Mode { get; }
    Task<Proxy?> SelectNextAsync(ProxyPool pool, CancellationToken ct);
    void NotifyFailure(ProxyPool pool, Guid failedProxyId);
    void NotifySuccess(ProxyPool pool, Guid succeededProxyId, LatencyMilliseconds latency);
}
```
All five strategies implement this. Registered in DI as Keyed Singletons keyed by `ProxyPoolMode`.

### 9.3 Scalability (50 Proxies)
- List UI: Virtualized DataGrid with filters (Type / Country / Status)
- Pool strategy state is **per-request non-blocking** — Interlocked.Increment for RR, no locks.

---

## 10. Testing Architecture

### 10.1 Test Types (User Requested)
| Test | تست می‌کند | خروجی |
|---|---|---|
| **Test Provider** | Provider connectivity + adapter works (optional: with first active key) | Status, Latency, HTTP Status, Rate Limit |
| **Test API Key** | Specific key + its provider, using specified proxy/pool | Status, Latency, HTTP Status, Rate Limit, Discovered Models count |
| **Test Proxy** | End-to-end request (e.g. `https://httpbin.org/ip` OR a test endpoint) via proxy | Status, Latency, IP returned, Country match |
| **Test All Keys** | Bulk: iterate ALL 1000 ApiKeys in parallel batches of `MaxParallelTests` | Progress + Summary |
| **Test All Providers** | Bulk: iterate ALL 100 Providers with their best default key | Progress + Summary |
| **Model Discovery** | Adapter-specific: hit models endpoint and cache | Full model list + count |

### 10.2 Orchestration
```csharp
public interface ITestRunner
{
    Task<IReadOnlyList<TestResult>> RunAsync(
        TestRunRequest request,           // Single / Bulk
        IProgress<TestProgressInfo>? progress,
        CancellationToken ct);
}
```
- Uses `SemaphoreSlim(MaxParallelTests)` for concurrency control.
- Each test call resolves proxy via `IProxySelector` (Section 7 priority chain).
- Each test call gets its own `HttpClient` named-client via `IHttpClientFactory`.
- Timeout enforced via `CancellationTokenSource.CancelAfter(TestTimeoutSeconds)`.

### 10.3 Error Classification
```csharp
public enum ErrorCategory
{
    Unauthorized = 0,     // HTTP 401; or auth error body message
    Forbidden = 1,        // HTTP 403; quota / plan / region blocked
    NotFound = 2,         // HTTP 404; adapter endpoint wrong
    Timeout = 3,          // TaskCanceledException / HttpRequestException (timeout)
    RateLimited = 4,      // HTTP 429 + Retry-After / X-RateLimit headers
    ServerError = 5,      // HTTP 5xx
    DnsError = 6,         // SocketError.HostNotFound
    SslError = 7,         // AuthenticationException (SslPolicyErrors)
    ProxyError = 8,       // Proxy refused / auth failed / tunnel failed
    NetworkError = 9,     // SocketError.ConnectionRefused / NetworkUnreachable
}
```
Implementation: `ErrorClassifier` examines `HttpRequestMessage`, caught Exception type, `HttpResponseMessage.StatusCode`, response body substrings, and maps to enum.

### 10.4 Latency & Timing
- Wall-clock from before `SendAsync` to after `EnsureSuccessStatusCode` (or failure).
- Recorded in `LatencyMilliseconds` value object (validated ≥ 0, ≤ configured max).

### 10.5 Rate Limit Parsing
Look for headers in order:
1. `X-RateLimit-Remaining`
2. `X-RateLimit-Reset` / `X-RateLimit-Reset-After`
3. `Retry-After` (seconds or HTTP-date)
4. Body JSON: `error.retry_after`, `retry_after_ms`

---

## 11. Security Architecture

### 11.1 Never-Log Policy
Anything implementing `ISecret`:
- API Key plaintext
- Proxy password
- Cloudflare Auth Token
- Cloudflare Worker Secret

... passes through `ISecretSanitizer` BEFORE appearing in:
- Log message template / property
- Exception message (wrap in `SanitizedException : Exception`)
- Debug output (`Debug.WriteLine` wrappers that drop secrets)
- Crash dumps (no public fields with secrets in any exception)

### 11.2 SecretSanitizer Rules
```csharp
public interface ISecretSanitizer
{
    string Sanitize(string? input);          // Replace [A-Za-z0-9_\-]{20,} with ***LENGTH*** if matches secret fingerprint registry
    string SanitizeHeaders(IEnumerable<KeyValuePair<string, IEnumerable<string>>> headers);
    Exception SanitizeException(Exception ex);
}
```
Also: global regex patterns mask `sk-[A-Za-z0-9]{20,}`, `Bearer [^\s"]{20,}`, `x-api-key [^\s"]{20,}` even if secret registry is stale.

### 11.3 Auto-Lock
After `AutoLockSeconds` idle time (no keyboard/mouse in MainWindow):
- Any in-memory `ProtectedString` already-decrypted buffers are zeroed and disposed.
- User must re-trigger `Reveal` after unlock.

### 11.4 DPAPI Blob Storage
```
%AppData%\ProviderHub\
  └─ secrets\
       └─ {entityType}_{id}.dpapi        # binary DPAPI-encrypted blob
```
DB stores only relative `StorageReference = "secrets/apikey_<guid>.dpapi"`.

### 11.5 Credential Manager Naming Convention
| نوع | Target Name در CredMgr |
|---|---|
| Cloudflare Auth Token | `ProviderHub/CloudflareToken/{workerId}` |
| Cloudflare Worker Secret | `ProviderHub/WorkerSecret/{workerId}` |
| Future exports | `ProviderHub/ExportKey/{format}` |
Credential Type: `CRED_TYPE_GENERIC`; Persist: `CRED_PERSIST_LOCAL_MACHINE`.

---

## 12. Integration Architecture

### 12.1 Integration Layer — Ports & Adapters (No Core Change)
```
ProviderHub.Core (Domain Model — Provider, ApiKey, Proxy, CloudflareWorker, Pool)
       ▲
       │ (Translate via Adapter)
       │
OmniRouteImportAdapter ─────► reads OmniRoute config JSON ──► translates to Core entities
NineRouterImportAdapter ────► reads 9Router yaml/json  ─────► translates to Core entities
OpenCodeImportAdapter ──────► reads OpenCode config    ─────► translates to Core entities
       │
       │ (Translate via Adapter using Template)
       ▼
OmniRouteExportAdapter ─────► uses OmniRouteConfigTemplate ──► produces OmniRoute JSON
NineRouterExportAdapter ─────► uses NineRouterConfigTemplate ─► produces 9Router YAML
OpenCodeExportAdapter ───────► uses OpenCodeConfigTemplate ───► produces OpenCode JSON
```

### 12.2 Interfaces (in Core.Abstractions)
```csharp
public interface IImportAdapter
{
    string FormatName { get; }                // "OmniRoute", "9Router", "OpenCode"
    string FormatVersion { get; }
    Task<ImportResult> ImportAsync(Stream input, CancellationToken ct);
}

public interface IExportAdapter
{
    string FormatName { get; }
    string FormatVersion { get; }
    Task<Stream> ExportAsync(ExportPayload payload, CancellationToken ct);
}

public class ExportPayload
{
    public IReadOnlyList<Provider> Providers { get; init; }
    public IReadOnlyList<ApiKey> ApiKeys { get; init; } // WITHOUT decrypting secrets!
    public IReadOnlyList<Proxy> Proxies { get; init; }
    public IReadOnlyList<CloudflareWorker> Workers { get; init; }
    public IReadOnlyList<ProxyPool> Pools { get; init; }
}
```

### 12.3 Export Templates
Each ExportAdapter owns a ConfigTemplate class:
- **OmniRouteConfigTemplate** — Maps Provider/Key/Proxy to OmniRoute `upstreams`, `providers`, `proxy` fields. If OmniRoute schema changes in future: only edit OmniRoute classes + Export Adapter. Core model stays.
- **NineRouterConfigTemplate** — Same for 9Router.
- **OpenCodeConfigTemplate** — Same for OpenCode.

Adapters are registered in DI via KeyedSingleton keyed by `FormatName`.

---

## 13. UI/UX Architecture

### 13.1 Aesthetic Goals
- **Windows 11 Look & Feel**: Mica/Acrylic backdrop, rounded corners 8px, 12px spacing, Segoe UI Variable font
- **WinUI 3 Controls**: NavigationView (Left), Pivot/TabView inside pages, DataGrid for tables (CommunityToolkit or CommunityToolkit.WinUI.Controls.DataGrid if available; else ListView with Grid)
- **Touch Friendly**: Min hit target 32×32 px; 16px margins; scroll viewer horizontal rail disabled on DataGrids
- **Responsive**: VisualState Adaptive triggers for 3 breakpoints — Narrow (<800px), Medium (<1280px), Wide (≥1280px)
- **Theme**: Light / Dark / System (switch in Settings) + Mica Backdrop always on (fallback: SolidColorBrush if Mica unsupported)

### 13.2 Fluent Iconography
- `FluentIcons` (WinUI built-in SymbolIcon + FontIcon Segoe Fluent)
- Color: Status colors = { Success = SystemFillColorSuccessBrush, ... }

### 13.3 UI Patterns
- **MVVM**: Every Page → 1 ViewModel. ViewModels are POCOs with `ObservableObject` (CT.MVVM). Commands via `[RelayCommand]` generator.
- **Messenger**: `WeakReferenceMessenger` for cross-VM events (ActiveProxyChanged / TestCompleted / ThemeChanged).
- **Validation**: Per-ViewModel Validator using CommunityToolkit DataAnnotations or custom (before save to DB).
- **Loading states**: `VisualState` = Loading / Loaded / Error skeleton; avoid blocking UI thread.
- **Long operation progress**: Test bulk-run shows ProgressRing + progress bar + cancel button.

### 13.4 Virtualization for Large Lists
| Page | تعداد پیش‌بینی | مورد استفاده |
|---|---|---|
| Providers | 100 | DataGrid + CollectionViewSource grouping by AdapterType |
| API Keys | 1000 | **IncrementalLoadingCollection** + **DataGrid virtualization** + search/filter textbox debounced 300ms |
| Proxies | 50 | DataGrid + Filters sidebar (Type / Country / Status) |
| Test History | 10,000+ | **Server-side paging** (skip/take 100 rows) + date range picker filter |

### 13.5 Bulk Actions
Multi-select in DataGrids:
- Delete
- Enable / Disable
- Assign to Pool
- Run test
- Export selected

### 13.6 Quick Switch (Proxy/Global Setting)
Title bar (custom — using `Window.ExtendsContentIntoTitleBar` + `SetTitleBar`) contains:
- Left: App Icon + Name
- Right: Proxy Quick Switch ComboBox, Test Summary Status, Theme toggle button, Window controls.

---

## 14. Navigation Structure

### 14.1 NavigationView Menu (Left Pane)
```
NavigationView (WinUI 3)
  ├─ NavigationItem: Dashboard            ⌂ Symbol: Home
  ├─ NavigationItem: Providers            ⎘ Symbol: Globe
  ├─ NavigationItem: API Keys             🔑 Symbol: Key
  ├─ Separator
  ├─ NavigationItem: Proxies              🌐 Symbol: World
  ├─ NavigationItem: Cloudflare Workers   ☁️ Symbol: Cloud    (NEW — is NOT under Proxies)
  ├─ NavigationItem: Proxy Pools          🔄 Symbol: Sync
  ├─ Separator
  ├─ NavigationItem: Test Center          ✅ Symbol: CheckboxComposite
  ├─ NavigationItem: Test History         🕘 Symbol: Clock
  ├─ Separator
  ├─ NavigationItem: Import               📥 Symbol: Import
  ├─ NavigationItem: Export               📤 Symbol: Export
  ├─ NavigationItem: Integrations         🔌 Symbol: Plug
  ├─ Separator
  └─ NavigationItem (Footer): Settings     ⚙️ Symbol: Setting
```

### 14.2 Key Changes From Proposal
- **Cloudflare Workers added as separate top-level Nav** (NOT under Proxies) — Because Cloudflare is first-class per Section 8.
- Proxy Pools kept as separate top-level.

### 14.3 Breadcrumb
Every page shows a `BreadcrumbBar` under the title: `ProviderHub › Providers › Edit Provider (Name)`

---

## 15. Performance Strategy

### 15.1 Target Loads (No UI Degradation)
- 100 Providers
- 1,000 API Keys
- 50 Proxies
- 10 Cloudflare Workers
- 10 Proxy Pools
- 10,000+ TestHistory rows

### 15.2 DB
- SQLite WAL Mode → concurrent reads + single write; queries run against snapshot (no UI block on write).
- `DbConnection` pooling via custom factory (max 10 connections), keep-open policy.
- All Lists retrieved with LIMIT + OFFSET for pagination (pages 100).
- DB operations NEVER on UI thread: use `Task.Run(() => repo...)` + `DispatcherQueue` to set VM properties.

### 15.3 UI
- Virtualized panels: `ItemsStackPanel` + `VirtualizingStackPanel.AreScrollSnapPointsRegular = True`
- **x:Bind (compiled bindings)** preferred over `{Binding}` for perf.
- Deferred scrolling: `ScrollViewer.IsDeferredScrollingEnabled = True` on DataGrids with 1000 rows.
- Images: none in MVP (icons only from Symbol).

### 15.4 Network
- `SocketsHttpHandler.PooledConnectionLifetime = 5 minutes` (recycles DNS, picks up new proxy instantly on Global Proxy change → factory recycle).
- `MaxParallelTests` limits concurrency (default 10).
- Bulk Test uses channels (producer/consumer) to feed `MaxParallelTests` workers.

### 15.5 Secrets Decryption
- **Lazy**: decrypt when needed for action (Test / Export / Reveal) — never on Page Load.
- Cached in memory only via `ProtectedString` (SecureString). Cleared on `AutoLockSeconds`.

---

## 16. Error Handling

### 16.1 Global Hooks
- `Application.UnhandledException` (WinUI 3): Log as FATAL (sanitized!), show `ContentDialog` → "An unexpected error occurred. Details have been logged."
- `AppDomain.CurrentDomain.UnhandledException`: Same.
- `TaskScheduler.UnobservedTaskException`: Mark observed, log ERROR sanitized.
- No crash dialogs leak secrets. EVER.

### 16.2 Result Pattern (Functional)
All application services use `Result<T>` / `Result`:
```csharp
public readonly struct Result<T>
{
    public bool IsSuccess { get; }
    public T? Value { get; }
    public ErrorCategory? ErrorCategory { get; }
    public string SanitizedErrorMessage { get; }
    public static Result<T> Success(T value);
    public static Result<T> Fail(ErrorCategory cat, string sanitizedMsg);
}
```
Exceptions are ONLY for truly exceptional (programming bugs, null refs) — not for business logic failures.

### 16.3 Per-Layer Error Handling
- **UI**: Catch `Result.Fail` → show InlineNotification (InfoBar Severity=Error) + auto-dismiss 8s.
- **Application**: Translate Infrastructure exceptions to `Result.Fail` with categorized `ErrorCategory`.
- **Infrastructure Networking**: Exceptions thrown (`HttpRequestException`, `SocketException`, `AuthenticationException` for SSL) caught by ErrorClassifier → `ErrorCategory` enum.

---

## 17. Testing Strategy

### 17.1 Test Pyramid
| Layer | Framework | درصد | چه چیزهایی |
|---|---|---|---|
| **Unit Tests** | xUnit (TBD در Phase 1) | 60% | Domain entities, Validators, DuplicateDetector, FingerprintService, ProxySelector priority, ErrorClassifier heuristics, Export/Import Adapter translations (mocked repositories) |
| **Integration Tests** | xUnit + SQLite In-Memory | 30% | Repository + SQLite schema, MigrationRunner, SecureStorage DPAPI round-trip, Proxy connection factory against local test proxy mock |
| **UI Tests** | FlaUI.UIA3 | 10% | Smoke: Launch app, Navigate 3 pages, Add Provider flow, Settings theme change |

### 17.2 No External Dependency in Unit Tests
- SQLite in-memory (`:memory:`) for integration.
- Mock `HttpMessageHandler` for HTTP stack tests.

### 17.3 Project
- ProviderHub.Tests references Core + Infrastructure.
- No reference to App project (UI tests separate assembly in Phase 3+).

---

## 18. MVP Phase Plan

> تمرکز MVP بر اساس الزامات شما: **مدیریت + تست + سازماندهی** — نه Gateway.

### Phase 1: Foundation (Scaffolding + Data + Core Services)
- [x] Architecture Finalized (This Document)
- [ ] Create 4 projects, Solution, References, NuGet.Config (offline source)
- [ ] Program + App host (DI, Serilog, AppSettings from DB)
- [ ] SQLite schema + MigrationRunner + V001..V003 migrations
- [ ] Repositories (Providers, ApiKeys, Proxies, CloudflareWorkers, Pools, TestHistory, Settings)
- [ ] Secure Storage Services (DPAPI + CredentialManager + Fingerprint + SecretSanitizer)
- [ ] Domain entities + ValueObjects + Enums
- [ ] DuplicateDetector Service
- [ ] **Deliverable**: Build passes + In-Memory DB tests for Repos + SecureStorage roundtrip.

### Phase 2: Networking + Proxy + Proxy Pool + Cloudflare Handler
- [ ] IProxyConnectionFactory — Http/Https handlers (WebProxy)
- [ ] SOCKS4 / SOCKS5 custom handlers (TCP-based)
- [ ] CloudflareProxyHandler (rewrite request)
- [ ] ProxySelector (Priority Chain: PerProvider → Pool → Global → DefaultPool → Direct)
- [ ] ProxyPool Strategy — Single + RoundRobin (simplest 2; Failover/Fastest/Random added in Phase 4+)
- [ ] **Deliverable**: Console/Test-run HTTP GET via each proxy type succeeds against httpbin local mock.

### Phase 3: Provider Adapters + Testing Engine + ErrorClassifier
- [ ] IProviderAdapter + OpenAICompatibleAdapter + AnthropicCompatibleAdapter + CustomRestAdapter
- [ ] ITestRunner (bulk + parallel + progress + cancel)
- [ ] ProviderTester / ApiKeyTester / ProxyTester / ModelDiscovery
- [ ] ErrorClassifier (10 categories)
- [ ] RateLimitParser
- [ ] **Deliverable**: Unit tests for adapters + classifier against mocked HTTP.

### Phase 4: UI — Main Shell + Core Pages + Quick Switch
- [ ] App.xaml + MainWindow (NavigationView + title bar + proxy quick switch)
- [ ] ThemeService (Light/Dark/System + Mica)
- [ ] NavigationService + DialogService
- [ ] DashboardPage + ProvidersPage (CRUD)
- [ ] ApiKeysPage (CRUD + lazy decrypt + virtualized list)
- [ ] ProxiesPage (CRUD + quick test)
- [ ] CloudflareWorkersPage (CRUD + health check)
- [ ] ProxyPoolsPage (Single/RR mode config + member CRUD)
- [ ] **Deliverable**: UI launches, all CRUD pages work, active proxy switch propagates instantly.

### Phase 5: Test Center, Test History, Import/Export/Integrations Pages + Settings
- [ ] TestCenterPage (all 6 test types + progress UI + cancel)
- [ ] TestHistoryPage (paginated, searchable, filters)
- [ ] ImportPage (OmniRoute/9Router/OpenCode — adapters stub with schema)
- [ ] ExportPage (OmniRoute/9Router/OpenCode — templates)
- [ ] IntegrationsPage (empty now — shows list of future integrations)
- [ ] SettingsPage (Theme, Proxy scope, Timeout, MaxParallel, Storage backend, AutoLock)
- [ ] **Deliverable**: Full end-to-end flow — add Provider+Key+Proxy, run Test, view History, Export JSON.

### Post-MVP (Future)
- Failover/Fastest/Random ProxyPool strategies
- Cloudflare deploy + management UI
- Deep UI tests (FlaUI)
- Advanced Search/Filters (Tags)
- Bulk deduplication wizard
- Backup/Restore encrypted DB

---

## 19. Risks / Limitations

| Risk | شدت | توضیح | راهکار |
|---|---|---|---|
| **SOCKS4/5 Handlers Custom Impl** | بالا | در پیش‌نیازها کتابخانه SOCKS آماده نیست؛ باید پیاده‌سازی کنیم | ابتدا با SshMock یا microproxy محلی تست کن؛ اگر پیچیده شد، از CommunityToolkit یا proxy abstraction lib (اگر در NuGet پیش‌نیازها هست — بررسی کن) استفاده کن |
| **Credential Manager P/Invoke** | متوسط | No NuGet CredentialManagement package in Pishniyaz | پیاده‌سازی مستقیم با `CredWriteW/CredReadW/CredDeleteW` via DllImport |
| **DataGrid Control** | متوسط | CommunityToolkit WinUI DataGrid باید در پیش‌نیازها بررسی شود | Fallback: `ListView + GridViewHeaderItem` در صورت نبود |
| **Offline Build Restore** | متوسط | باید اطمینان حاصل شود که 4 پروژه با NuGet.Config به تنها محلی restore می‌شوند | NuGet.Config در solution root، packageSources.clear() + فقط LocalOffline |
| **DPAPI roaming** | پایین | اگر کاربر روی Domain + Roaming Profile باشد، DPAPI user scope قابل انتقال است ولی در Workgroup معمولاً Machine/User تضمین می‌شود | در Settings به کاربر اطلاع بده: "Secrets به این ویندوز و این کاربر گره خورده‌اند" |
| **Large Test History growth** | پایین | 10K+ rows, SQLite performance acceptable | Auto purge: در Settings، گزینه Keep last N records (default 10000) + compact/VACUUM بر اساس trigger |
| **Cloudflare Worker URL auth security** | بالا | WorkerSecret در HTTP header sent over HTTPS (OK) اما نباید در Log ذخیره شود | SecretSanitizer pattern: `cf-worker-secret:*`, `Proxy-Authorization:*` همیشه قبل از Logging حذف می‌شوند |
| **1000 Key virtualization** | پایین | اگر DataGrid انتخاب درست نباشد، UI گیر می‌کند | IncrementalLoadingCollection + x:Bind + Data Virtualization review در Phase 4 |

---

## 20. Final Development Rules

### 20.1 Discipline Rules
1. **No Secrets in Plain Text**: API Key/Password/Token — NEVER in DB as plain, NEVER in log/exception/debug/console output. All pass through `ISecretSanitizer`.
2. **Layered Dependencies**: App → Core ← Infrastructure. NEVER `using ProviderHub.Infrastructure;` from Core. NEVER call WinUI APIs from Core/Infrastructure.
3. **Async All I/O**: DB, Network, File, SecureStorage — all `async/await`; no `.Result`, no `.Wait()`, no `Task.Run` for I/O (only for CPU-bound computations).
4. **Result Over Exceptions**: Business failures use `Result<T>.Fail()`. Exceptions only for bugs.
5. **MVVM Pure**: Views → ViewModels only via Bindings + Messenger. No code-behind event handlers touching state.
6. **Virtualize Large Lists**: Any ListView/DataGrid potentially showing >100 rows MUST be virtualized.
7. **Cancellable Long Ops**: Every test / bulk operation takes a `CancellationToken`. UI shows Cancel button.
8. **WAL Always On**: SQLite opens with `PRAGMA journal_mode=WAL;` (enforced in ConnectionFactory).
9. **Fingerprint Everywhere**: Duplicate detection via Fingerprint on add/edit — enforced at Application Service layer (DuplicateDetector) before hitting DB, but also DB UNIQUE constraint as safety net.
10. **No Gateway Logic**: ProviderHub will NOT listen on ports, NOT route traffic, NOT implement request-forwarding at scale. Keep testing only.

### 20.2 Naming Conventions
| مورد | قاعده |
|---|---|
| Namespace | PascalCase: `ProviderHub.Core.Domain.Entities` |
| Class / Interface | PascalCase; interfaces start with `I` |
| Private fields | `_camelCase` with leading underscore |
| Local vars / params | camelCase |
| DB Tables / Columns | PascalCase (matching C#) |
| SQLite migration names | `V{3-digit version}_{Description}.cs` |
| XAML Files | Match ViewModel name + "Page" (ProvidersViewModel → ProvidersPage) |

### 20.3 Code Style
- Use `File-scoped namespaces` (C# 10+)
- `Nullable = enable` in all csproj
- `ImplicitUsings = enable` in Core + Infrastructure (not App — keep explicit WinUI usings)
- Primary constructors for simple DTOs; classical constructors for entities with invariants
- All public API on Core interfaces XML-documented (`///`)

### 20.4 Build & Solution
- Solution Configuration: Debug / Release (x64 only — no x86, no ARM64 for MVP)
- Self-contained: `WindowsAppSDKSelfContained=true`
- Packaged: `WindowsPackageType=None` (unpackaged)
- NuGet.Config in solution root points ONLY to `G:\4.Pishniyaz\02-NuGet-Packages` (offline)
- Appx manifest (if needed later): only in Phase 5+ — MVP runs unpackaged.

---

**FINAL STATUS**: این معماری تثبیت‌شده و آماده شروع Phase 1 است. پس از تأیید شما، ساختار چهارپروژه‌ای + پیاده‌سازی Foundation (Phase 1) ساخته می‌شود.
