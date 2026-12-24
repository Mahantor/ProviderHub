using ProviderHub.App;

namespace ProviderHub.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            global::WinRT.ComWrappersSupport.InitializeComWrappers();
            global::Microsoft.UI.Xaml.Application.Start(_ =>
            {
                var context = new global::Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext(
                    global::Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());
                global::System.Threading.SynchronizationContext.SetSynchronizationContext(context);
                App.XamlGeneratedCreateApplicationInstance();
            });
            return 0;
        }
        catch (Exception ex)
        {
            try { Serilog.Log.Fatal(ex, "ProviderHub terminated unexpectedly."); } catch { }
            return -1;
        }
        finally
        {
            try { Serilog.Log.CloseAndFlush(); } catch { }
        }
    }
}
