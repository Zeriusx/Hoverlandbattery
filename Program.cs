namespace BatteryGlass;

internal static class Program
{
    private const string InstanceMutexName = @"Local\BatteryGlass.SingleInstance";

    [STAThread]
    private static void Main()
    {
        using var instanceMutex = new Mutex(true, InstanceMutexName, out var createdNew);
        if (!createdNew)
            return;

        try
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new TrayApplicationContext());
        }
        finally
        {
            instanceMutex.ReleaseMutex();
        }
    }
}
