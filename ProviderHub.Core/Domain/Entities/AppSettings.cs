using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.Core.Domain.Entities;

public class AppSettings
{
    public int Id => 1;
    public ProxyScope ActiveProxyScope { get; private set; }
    public Guid? ActiveGlobalProxyId { get; private set; }
    public Guid? ActiveDefaultProxyPoolId { get; private set; }
    public ThemeMode ThemeMode { get; private set; }
    public double WindowWidth { get; private set; }
    public double WindowHeight { get; private set; }
    public int TestTimeoutSeconds { get; private set; }
    public int MaxParallelTests { get; private set; }
    public SecureStorageBackend DefaultStorageBackend { get; private set; }
    public int AutoLockSeconds { get; private set; }

    private AppSettings() { }

    private AppSettings(ProxyScope activeProxyScope, Guid? activeGlobalProxyId, Guid? activeDefaultProxyPoolId,
        ThemeMode themeMode, double windowWidth, double windowHeight,
        int testTimeoutSeconds, int maxParallelTests, SecureStorageBackend defaultStorageBackend, int autoLockSeconds)
    {
        ActiveProxyScope = activeProxyScope;
        ActiveGlobalProxyId = activeGlobalProxyId;
        ActiveDefaultProxyPoolId = activeDefaultProxyPoolId;
        ThemeMode = themeMode;
        WindowWidth = windowWidth;
        WindowHeight = windowHeight;
        TestTimeoutSeconds = testTimeoutSeconds;
        MaxParallelTests = maxParallelTests;
        DefaultStorageBackend = defaultStorageBackend;
        AutoLockSeconds = autoLockSeconds;
    }

    public static AppSettings Default() => new(
        activeProxyScope: ProxyScope.Direct,
        activeGlobalProxyId: null,
        activeDefaultProxyPoolId: null,
        themeMode: ThemeMode.System,
        windowWidth: 1210,
        windowHeight: 700,
        testTimeoutSeconds: 30,
        maxParallelTests: 10,
        defaultStorageBackend: SecureStorageBackend.Disabled,
        autoLockSeconds: 300);

    public void UpdateProxySettings(ProxyScope scope, Guid? activeGlobalProxyId, Guid? activeDefaultProxyPoolId)
    {
        ActiveProxyScope = scope;
        ActiveGlobalProxyId = activeGlobalProxyId;
        ActiveDefaultProxyPoolId = activeDefaultProxyPoolId;
    }

    public void UpdateUiSettings(ThemeMode themeMode, double windowWidth, double windowHeight)
    {
        ThemeMode = themeMode;
        WindowWidth = Math.Clamp(windowWidth, 1210, 2560);
        WindowHeight = Math.Clamp(windowHeight, 700, 1440);
    }

    public void UpdateTestSettings(int testTimeoutSeconds, int maxParallelTests)
    {
        TestTimeoutSeconds = Math.Clamp(testTimeoutSeconds, 1, 600);
        MaxParallelTests = Math.Clamp(maxParallelTests, 1, 200);
    }

    public void UpdateSecuritySettings(SecureStorageBackend defaultStorageBackend, int autoLockSeconds)
    {
        DefaultStorageBackend = defaultStorageBackend;
        AutoLockSeconds = Math.Clamp(autoLockSeconds, 0, 36000);
    }
}
