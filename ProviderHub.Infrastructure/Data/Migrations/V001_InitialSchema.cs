using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

public sealed class V001_InitialSchema : IMigration
{
    public int Version => 1;
    public string Description => "Initial schema: Providers, ApiKeys, Proxies, CloudflareWorkers, ProxyPools, ProxyPoolMembers, TestHistory, AppSettings, SchemaVersion";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS Providers (
                Id                  TEXT NOT NULL PRIMARY KEY,
                Name                TEXT NOT NULL,
                DisplayName         TEXT NOT NULL,
                BaseUrl             TEXT NOT NULL,
                NormalizedBaseUrl   TEXT NOT NULL,
                AdapterType         INTEGER NOT NULL DEFAULT 0,
                CustomAdapterConfig TEXT NULL,
                Description         TEXT NULL,
                DefaultModelId      TEXT NULL,
                Priority            INTEGER NOT NULL DEFAULT 0,
                IsEnabled           INTEGER NOT NULL DEFAULT 1,
                MaxRequestsPerMinute INTEGER NULL,
                Fingerprint         TEXT NOT NULL UNIQUE,
                CreatedAt           TEXT NOT NULL,
                UpdatedAt           TEXT NOT NULL,
                UNIQUE(NormalizedBaseUrl)
            );
            CREATE INDEX IF NOT EXISTS IX_Providers_IsEnabled ON Providers(IsEnabled);
            CREATE INDEX IF NOT EXISTS IX_Providers_AdapterType ON Providers(AdapterType);

            CREATE TABLE IF NOT EXISTS ApiKeys (
                Id                  TEXT NOT NULL PRIMARY KEY,
                ProviderId          TEXT NOT NULL,
                Label               TEXT NOT NULL,
                StorageReference    TEXT NULL,
                StorageBackend      INTEGER NOT NULL DEFAULT 1,
                Fingerprint         TEXT NOT NULL,
                ModelOverride       TEXT NULL,
                UsageLimit          INTEGER NULL,
                UsageCount          INTEGER NOT NULL DEFAULT 0,
                ExpiresAt           TEXT NULL,
                Status              INTEGER NOT NULL DEFAULT 0,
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

            CREATE TABLE IF NOT EXISTS CloudflareWorkers (
                Id                  TEXT NOT NULL PRIMARY KEY,
                Name                TEXT NOT NULL,
                WorkerUrl           TEXT NOT NULL,
                TokenStorageReference TEXT NULL,
                TokenStorageBackend INTEGER NOT NULL DEFAULT 1,
                AccountId           TEXT NULL,
                ZoneId              TEXT NULL,
                WorkerScriptName    TEXT NULL,
                HealthCheckIntervalSec INTEGER NULL DEFAULT 60,
                ExpectedHealthResponse TEXT NULL,
                MaxConcurrentConn   INTEGER NULL,
                RoutingMode         INTEGER NOT NULL DEFAULT 0,
                LastHealthCheckAt   TEXT NULL,
                LastHealthStatus    INTEGER NULL,
                LastHealthLatencyMs INTEGER NULL,
                IsEnabled           INTEGER NOT NULL DEFAULT 1,
                CreatedAt           TEXT NOT NULL,
                UpdatedAt           TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_CloudflareWorkers_IsEnabled ON CloudflareWorkers(IsEnabled);

            CREATE TABLE IF NOT EXISTS Proxies (
                Id                  TEXT NOT NULL PRIMARY KEY,
                Name                TEXT NOT NULL,
                ProxyType           INTEGER NOT NULL,
                Host                TEXT NOT NULL,
                Port                INTEGER NOT NULL,
                AuthMethod          INTEGER NOT NULL DEFAULT 0,
                Username            TEXT NULL,
                PasswordStorageReference TEXT NULL,
                PasswordStorageBackend INTEGER NOT NULL DEFAULT 1,
                CloudflareWorkerId  TEXT NULL,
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

            CREATE TABLE IF NOT EXISTS ProxyPools (
                Id                  TEXT NOT NULL PRIMARY KEY,
                Name                TEXT NOT NULL,
                Description         TEXT NULL,
                PoolMode            INTEGER NOT NULL,
                IsDefaultPool       INTEGER NOT NULL DEFAULT 0,
                FailoverTimeoutMs   INTEGER NULL DEFAULT 5000,
                FailoverMaxRetries  INTEGER NULL DEFAULT 3,
                FastestRefreshIntervalSec INTEGER NULL DEFAULT 300,
                CreatedAt           TEXT NOT NULL,
                UpdatedAt           TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS UX_ProxyPools_IsDefaultPool ON ProxyPools(IsDefaultPool) WHERE IsDefaultPool = 1;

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

            CREATE TABLE IF NOT EXISTS TestHistory (
                Id                  INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                ProviderId          TEXT NULL,
                ApiKeyId            TEXT NULL,
                ProxyId             TEXT NULL,
                CloudflareWorkerId  TEXT NULL,
                TestType            INTEGER NOT NULL,
                Status              INTEGER NOT NULL,
                ErrorCategory       INTEGER NULL,
                SanitizedErrorMessage TEXT NULL,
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

            CREATE TABLE IF NOT EXISTS AppSettings (
                Id                  INTEGER NOT NULL PRIMARY KEY CHECK (Id = 1),
                ActiveProxyScope    INTEGER NOT NULL DEFAULT 3,
                ActiveGlobalProxyId TEXT NULL,
                ActiveDefaultProxyPoolId TEXT NULL,
                ThemeMode           INTEGER NOT NULL DEFAULT 2,
                WindowWidth         REAL NOT NULL DEFAULT 1280,
                WindowHeight        REAL NOT NULL DEFAULT 800,
                TestTimeoutSeconds  INTEGER NOT NULL DEFAULT 30,
                MaxParallelTests    INTEGER NOT NULL DEFAULT 10,
                DefaultStorageBackend INTEGER NOT NULL DEFAULT 0,
                AutoLockSeconds     INTEGER NOT NULL DEFAULT 300,
                FOREIGN KEY (ActiveGlobalProxyId) REFERENCES Proxies(Id) ON DELETE SET NULL,
                FOREIGN KEY (ActiveDefaultProxyPoolId) REFERENCES ProxyPools(Id) ON DELETE SET NULL
            );
            """;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
