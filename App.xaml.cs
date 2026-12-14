using System.Threading;
using System.Windows;
using Isla.Services;

namespace Isla;

public partial class App : Application
{
    private Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        string instance = "Isla.SingleInstance";
#if DEBUG
        if (e.Args.Length == 2) instance += ".Test"; // the test runs below work next to the installed Isla
#endif
        _singleInstance = new Mutex(true, instance, out bool isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }

        // The island is tiny, so CPU rendering is smooth and avoids the GPU driver
        // committing ~600 MB into the process (measured on this laptop's NVIDIA/Intel setup).
        // Set ISLA_GPU=1 to opt back into hardware rendering.
        if (System.Environment.GetEnvironmentVariable("ISLA_GPU") != "1")
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        base.OnStartup(e);

        // A feature failing shouldn't take the whole island down: log it and carry on.
        DispatcherUnhandledException += (_, args) =>
        {
            Log(args.Exception);
            args.Handled = true;
        };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log(args.Exception);
            args.SetObserved();
        };

        var settings = AppSettings.Current;
        if (!settings.FirstRunDone)
        {
            _ = StartupRegistration.SetAsync(true);
            settings.FirstRunDone = true;
            settings.Save();
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
#if DEBUG
        if (e.Args.Length == 2 && e.Args[0] == "--snapshot") _ = window.SnapshotAsync(e.Args[1]);
        if (e.Args.Length == 2 && e.Args[0] == "--readme") _ = window.ReadmeShotAsync(e.Args[1]);
        if (e.Args.Length == 2 && e.Args[0] == "--notestest") _ = window.NotesTestAsync(e.Args[1]);
#endif
    }

    /// <summary>Appends to %AppData%\Isla\error.log.</summary>
    internal static void Log(System.Exception ex)
    {
        try
        {
            var dir = System.IO.Path.Combine(
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "Isla");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "error.log"),
                $"[{System.DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
