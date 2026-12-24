using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ProviderHub.App.Services;
using ProviderHub.App.ViewModels;
using ProviderHub.App.Views;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.ImportExport;
using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Application.Abstractions.Providers;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Application.Services;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Shared;
using ProviderHub.Infrastructure.Data;
using ProviderHub.Infrastructure.Data.Migrations;
using ProviderHub.Infrastructure.ImportExport;
using ProviderHub.Infrastructure.Networking;
using ProviderHub.Infrastructure.Providers;
using ProviderHub.Infrastructure.Security;
using ProviderHub.Infrastructure.Testing;
using Serilog;

namespace ProviderHub.App;

/// <summary>
/// Central composition root: builds the Generic Host, wires Serilog,
/// registers Infrastructure repositories/services, and prepares DI.
/// </summary>
public static class AppHostBuilder
{
    public static string DatabasePath { get; private set; } = string.Empty;

    public static IHost Build()
    {
        // Paths — %APPDATA%\Fluent\ProviderHub\{logs,secrets,providerhub.db}
        // (resolved dynamically). This is the ONLY live data location: deleting it
        // is a full reset. One-time migration copies whatever an older build left in
        // %USERPROFILE%\Documents\ProviderHub; a second repair flattens the
        // secrets/secrets layout an earlier build produced.
        string appDataRoot = Constants.GetDataRoot();
        DataDirectoryMigrator.MigrateLegacyRoots(appDataRoot);
        DataDirectoryMigrator.FlattenNestedSecretsDir(appDataRoot);
        Directory.CreateDirectory(appDataRoot);
        string logsFolder = Path.Combine(appDataRoot, Constants.LogFolderName);
        Directory.CreateDirectory(logsFolder);
        Directory.CreateDirectory(Path.Combine(appDataRoot, Constants.SecretsFolderName));
        DatabasePath = Path.Combine(appDataRoot, Constants.DatabaseFileName);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
            .MinimumLevel.Override("System", Serilog.Events.LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.File(
                Path.Combine(logsFolder, "providerhub-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();

        IHostBuilder builder = Host.CreateDefaultBuilder()
            .UseSerilog()
            .ConfigureServices((ctx, services) =>
            {
                // ---- Data layer ----
                services.AddSingleton<ISqliteConnectionFactory>(sp =>
                    new SqliteConnectionFactory(Path.GetDirectoryName(DatabasePath)));
                services.AddSingleton<IMigrationRunner>(sp =>
                    new MigrationRunner(
                        sp.GetRequiredService<ISqliteConnectionFactory>(),
                        MigrationRunner.DiscoverFromAssembly(typeof(SqliteConnectionFactory).Assembly),
                        sp.GetRequiredService<ILogger<MigrationRunner>>()));

                services.AddScoped<IUnitOfWork, UnitOfWork>();
                services.AddScoped(sp => (UnitOfWork)sp.GetRequiredService<IUnitOfWork>());

                // ---- Secure storage backends ----
                // NOTE: plaintext first — Disabled is the default backend, and
                // MultiBackendSecureStorageService.For falls back to the first
                // registered backend when a stored backend id is unknown.
                // NOTE: the services take the DATA ROOT and append secrets/... themselves.
                services.AddSingleton<PlaintextFileStorageService>(sp =>
                    new PlaintextFileStorageService(customDataRootDir: appDataRoot));
                services.AddSingleton<ISecureStorageService>(sp => sp.GetRequiredService<PlaintextFileStorageService>());
                services.AddSingleton<DpapiSecureStorageService>(sp =>
                    new DpapiSecureStorageService(customDataRootDir: appDataRoot));
                services.AddSingleton<ISecureStorageService>(sp => sp.GetRequiredService<DpapiSecureStorageService>());
                services.AddSingleton<CredentialManagerStorage>();
                services.AddSingleton<ISecureStorageService>(sp => sp.GetRequiredService<CredentialManagerStorage>());
                services.AddSingleton<IMultiBackendSecureStorageService, MultiBackendSecureStorageService>();
                services.AddSingleton<ISecretResolver, SecretResolver>();
                services.AddScoped<ILegacySecretMigrator, LegacySecretMigrator>();
                services.AddScoped<IProviderTxtStore, ProviderTxtStore>();

                // ---- Security helpers ----
                services.AddSingleton<IFingerprintService, FingerprintService>();
                services.AddSingleton<ISecretSanitizer, SecretSanitizer>();
                services.AddSingleton<IDuplicateDetector, DuplicateDetector>();

                // ---- Networking ----
                services.AddSingleton<IHttpClientFactoryService, HttpClientFactoryService>();
                services.AddSingleton<IProxyPoolStrategyResolver, ProxyPoolStrategyResolver>();
                services.AddSingleton<IProxySelector, ProxySelector>();

                // ---- Provider adapters ----
                services.AddSingleton<IProviderAdapterFactory, ProviderAdapterFactory>();
                services.AddSingleton<IProviderValidator, ProviderValidator>();
                services.AddSingleton<IModelSyncService, ModelSyncService>();
                services.AddSingleton<IModelTester, ModelTester>();
                services.AddSingleton<ICloudflareDeployService, CloudflareDeployService>();

                // ---- Testing engine ----
                services.AddSingleton<IErrorClassifier, ErrorClassifier>();
                services.AddSingleton<IRateLimitParser, RateLimitParser>();
                services.AddSingleton<IProviderTester, ProviderTester>();
                services.AddSingleton<IApiKeyTester, ApiKeyTester>();
                services.AddSingleton<IProxyTester, ProxyTester>();
                services.AddSingleton<ICloudflareWorkerTester, CloudflareWorkerTester>();
                services.AddSingleton<IModelDiscoveryService, ModelDiscoveryService>();
                services.AddSingleton<TestRunner>();

                // ---- Import / Export ----
                services.AddSingleton<IImportService, ImportService>();
                services.AddSingleton<IExportService, ExportService>();
                services.AddSingleton<IExportKeyProvider, SecretResolverKeyProvider>();
                services.AddSingleton<IClipboardFormatter, ClipboardFormatter>();

                // ---- App services ----
                services.AddSingleton<IStartupInitializer, StartupInitializer>();
                services.AddSingleton<MainWindow>();

                // ---- ViewModels ----
                services.AddSingleton<DashboardViewModel>();
                services.AddSingleton<ProvidersViewModel>();
                services.AddSingleton<ProviderDetailViewModel>();
                services.AddSingleton<ApiKeysViewModel>();
                services.AddSingleton<ProxiesViewModel>();
                services.AddSingleton<ImportViewModel>();
                services.AddSingleton<ExportViewModel>();
                services.AddSingleton<SettingsViewModel>();
            });

        return builder.Build();
    }
}
