using System.Configuration;
using System.Data;
using System.IO;
using System.Windows;

namespace GeoStudio;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, args) =>
        {
            try
            {
                var asmName = new System.Reflection.AssemblyName(args.Name).Name;
                string candidate = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"{asmName}.dll");
                if (File.Exists(candidate))
                {
                    return System.Reflection.Assembly.LoadFrom(candidate);
                }
            }
            catch { }
            return null;
        };

        DispatcherUnhandledException += (s, args) =>
        {
            System.Diagnostics.Debug.WriteLine($"[UNHANDLED UI EXCEPTION] {args.Exception}");
            MessageBox.Show($"An unexpected error occurred:\n{args.Exception.Message}", "GeoStudio", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[FATAL DOMAIN EXCEPTION] {ex}");
                MessageBox.Show($"Application error:\n{ex.Message}", "GeoStudio Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };

        Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", "0x00FFFFFF");

        try
        {
            // Pin bundled VC++ runtime + initialize GDAL on the main thread before any
            // WebView2 or OpenFileDialog shell extension can load older runtime DLLs.
            Raster.GdalCacheManager.Initialize();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Failed to initialize GDAL geospatial engine:\n{ex.Message}\n\nEnsure the application's 'runtimes\\win-x64\\native' folder is intact.",
                "GeoStudio Startup Warning",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        if (e.Args.Length > 1 && e.Args[0] == "--test-preview")
        {
            try
            {
                var meta = Raster.GdalRasterService.InspectAndGeneratePreview(e.Args[1]);
                long sz = File.Exists(meta.PreviewImagePath) ? new FileInfo(meta.PreviewImagePath).Length : 0;
                Console.WriteLine($"TEST_RESULT|IsElevation={meta.IsElevation}|Min={meta.MinElevation}|Max={meta.MaxElevation}|PreviewPath={meta.PreviewImagePath}|FileSize={sz}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"TEST_ERR: {ex.Message}\n{ex.StackTrace}");
            }
            Shutdown();
            return;
        }
        base.OnStartup(e);

        try
        {
            var initialSettings = GeoStudio.Services.GeoStudioSettingsService.Current;
            GeoStudio.UI.Services.ThemeService.ApplyTheme(initialSettings.Theme);
        }
        catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        base.OnExit(e);
    }
}

