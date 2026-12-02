namespace Nevada;

internal static class Program
{
    private static Mutex _mutex;

    [STAThread]
    private static void Main()
    {
        // Solo una copia a la vez (el instalador también usa este nombre para saber si está abierta).
        _mutex = new Mutex(true, "Nevada.SnowOverlay.SingleInstance", out bool first);
        if (!first) return;

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); // coordenadas en píxeles reales en cada monitor
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new NevadaApp());
        ReleaseSingleInstance();
    }

    /// <summary>Suelta el candado para que el instalador de una actualización no nos vea abiertos.</summary>
    public static void ReleaseSingleInstance()
    {
        if (_mutex == null) return;
        try { _mutex.ReleaseMutex(); } catch { }
        _mutex.Dispose();
        _mutex = null;
    }
}
