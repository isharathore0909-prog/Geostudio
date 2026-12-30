using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GeoStudio.Config;
using GeoStudio.Python;
using GeoStudio.UI.Console;
using Microsoft.Win32;

namespace GeoStudio.UI.Dialogs.Common
{
    public partial class PythonEngineManagerWindow : Window
    {
        public sealed class PackageRow
        {
            public string Name { get; set; } = "";
            public string Version { get; set; } = "";
        }

        public sealed class ReadinessRow
        {
            public string Name { get; set; } = "";
            public string Status { get; set; } = "";
            public string Details { get; set; } = "";
        }

        private readonly PythonConsoleView? _consoleView;
        private List<PackageRow> _allPackages = new();
        private bool _isBusy;

        public PythonEngineManagerWindow(PythonConsoleView? consoleView = null)
        {
            InitializeComponent();
            _consoleView = consoleView;
            Loaded += async (_, _) =>
            {
                RefreshPathDisplay();
                await RefreshAllAsync();
            };
        }

        private void RefreshPathDisplay()
        {
            TxtPythonPath.Text = PythonPipelineService.ResolvePythonExecutable();
        }

        private void SetBusy(bool busy, string status)
        {
            _isBusy = busy;
            TxtStatus.Text = status;
            BtnTestEngine.IsEnabled = !busy;
            BtnPipInstall.IsEnabled = !busy;
            BtnInstallWheel.IsEnabled = !busy;
            BtnRefreshPackages.IsEnabled = !busy;
            BtnUpdatePackage.IsEnabled = !busy;
            BtnUninstallPackage.IsEnabled = !busy;
        }

        private void AppendLog(string line)
        {
            Dispatcher.InvokeAsync(() =>
            {
                TxtLog.AppendText(line + Environment.NewLine);
                TxtLog.ScrollToEnd();
            });
        }

        private async Task RefreshAllAsync()
        {
            await LoadInstalledPackagesAsync();
            await RunEngineDiagnosticsAsync();
        }

        private ProcessStartInfo BuildPythonStartInfo(string args)
        {
            string pythonExe = PythonPipelineService.ResolvePythonExecutable();
            var psi = new ProcessStartInfo
            {
                FileName = pythonExe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ? "cmd.exe" : pythonExe,
                Arguments = pythonExe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
                    ? $"/c \"\"{pythonExe}\" {args}\""
                    : args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(PythonPipelineService.ResolveBridgeScriptPath())
                                   ?? AppDomain.CurrentDomain.BaseDirectory
            };

            string engineDir = ProjectPaths.Python.EngineDir;
            if (Directory.Exists(engineDir))
            {
                string existing = Environment.GetEnvironmentVariable("PYTHONPATH") ?? "";
                psi.EnvironmentVariables["PYTHONPATH"] = $"{engineDir};{existing}";
            }
            return psi;
        }

        private async Task<(int ExitCode, string StdOut, string StdErr)> RunPythonCommandAsync(string args, bool streamToLog = false)
        {
            return await Task.Run(() =>
            {
                var stdout = new StringBuilder();
                var stderr = new StringBuilder();

                using var proc = new Process { StartInfo = BuildPythonStartInfo(args) };
                proc.OutputDataReceived += (_, e) =>
                {
                    if (e.Data == null) return;
                    stdout.AppendLine(e.Data);
                    if (streamToLog) AppendLog(e.Data);
                };
                proc.ErrorDataReceived += (_, e) =>
                {
                    if (e.Data == null) return;
                    stderr.AppendLine(e.Data);
                    if (streamToLog) AppendLog("[err] " + e.Data);
                };

                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                proc.WaitForExit();
                return (proc.ExitCode, stdout.ToString(), stderr.ToString());
            });
        }

        private async Task LoadInstalledPackagesAsync()
        {
            SetBusy(true, "Loading installed packages...");
            try
            {
                var (code, output, err) = await RunPythonCommandAsync("-m pip list --format=json");
                if (code == 0 && !string.IsNullOrWhiteSpace(output))
                {
                    var rows = JsonSerializer.Deserialize<List<PackageRow>>(output, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    }) ?? new List<PackageRow>();
                    _allPackages = rows.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
                    ApplyPackageFilter();
                    SetBusy(false, $"Loaded {_allPackages.Count} installed Python packages.");
                }
                else
                {
                    AppendLog($"pip list failed: {err}");
                    SetBusy(false, "Could not list packages.");
                }
            }
            catch (Exception ex)
            {
                AppendLog($"Error listing packages: {ex.Message}");
                SetBusy(false, "Error loading packages.");
            }
        }

        private void ApplyPackageFilter()
        {
            string q = TxtPackageSearch.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(q))
            {
                PackagesGrid.ItemsSource = _allPackages;
            }
            else
            {
                PackagesGrid.ItemsSource = _allPackages
                    .Where(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
        }

        private async Task RunEngineDiagnosticsAsync()
        {
            SetBusy(true, "Testing Python engine & geospatial modules...");
            try
            {
                const string probe =
                    "import sys, json, importlib; " +
                    "mods = ['numpy','scipy','osgeo.gdal','rasterio','geopandas','shapely','pyproj','laspy','duckdb','matplotlib']; " +
                    "res = []; " +
                    "\nfor m in mods:\n" +
                    "    try:\n" +
                    "        mod = importlib.import_module(m); " +
                    "        ver = getattr(mod, '__version__', getattr(mod, 'VersionInfo', lambda: 'ok') if m=='osgeo.gdal' else 'installed'); " +
                    "        res.append({'name': m, 'status': 'Ready', 'details': str(ver)})\n" +
                    "    except Exception as ex:\n" +
                    "        res.append({'name': m, 'status': 'Missing', 'details': str(ex)})\n" +
                    "tasks = 0\n" +
                    "try:\n" +
                    "    import pipeline_bridge; tasks = len(pipeline_bridge.TASK_MODULE_MAP)\n" +
                    "except Exception: pass\n" +
                    "print(json.dumps({'version': sys.version.split()[0], 'tasks': tasks, 'modules': res}))";

                string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(probe));
                var (code, output, err) = await RunPythonCommandAsync(
                    $"-c \"import base64; exec(base64.b64decode('{b64}').decode('utf-8'))\"");

                if (code == 0 && !string.IsNullOrWhiteSpace(output))
                {
                    using var doc = JsonDocument.Parse(output.Trim());
                    var root = doc.RootElement;
                    string ver = root.GetProperty("version").GetString() ?? "?";
                    int tasks = root.GetProperty("tasks").GetInt32();

                    var list = new List<ReadinessRow>();
                    int readyCount = 0;
                    foreach (var item in root.GetProperty("modules").EnumerateArray())
                    {
                        string status = item.GetProperty("status").GetString() ?? "";
                        if (status == "Ready") readyCount++;
                        list.Add(new ReadinessRow
                        {
                            Name = item.GetProperty("name").GetString() ?? "",
                            Status = status,
                            Details = item.GetProperty("details").GetString() ?? ""
                        });
                    }

                    ReadinessGrid.ItemsSource = list;
                    TxtReadinessSummary.Text = $"{readyCount} of {list.Count} core geospatial libraries ready.";
                    SetBusy(false, $"Engine healthy — Python {ver}");
                }
                else
                {
                    AppendLog($"Engine probe failed: {err}");
                    SetBusy(false, "Engine test failed.");
                }
            }
            catch (Exception ex)
            {
                AppendLog($"Engine test error: {ex.Message}");
                SetBusy(false, "Engine test error.");
            }
        }

        private async void BtnTestEngine_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            AppendLog("=== Running Engine Diagnostics ===");
            await RunEngineDiagnosticsAsync();
        }

        private void BtnBrowsePython_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select Python Executable",
                Filter = "Python Executable (python.exe;*.bat)|python.exe;*.bat|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                PythonPipelineService.SetCustomPythonExecutable(dlg.FileName);
                RefreshPathDisplay();
                AppendLog($"Switched Python executable to: {dlg.FileName}");
                _ = RefreshAllAsync();
            }
        }

        private void BtnResetPython_Click(object sender, RoutedEventArgs e)
        {
            PythonPipelineService.SetCustomPythonExecutable(null);
            RefreshPathDisplay();
            AppendLog("Reset Python executable to default resolution.");
            _ = RefreshAllAsync();
        }

        private async void BtnRestartConsole_Click(object sender, RoutedEventArgs e)
        {
            if (_consoleView == null)
            {
                AppendLog("Open the Python Console first to restart its session.");
                return;
            }
            _consoleView.Shutdown();
            _consoleView.EnsureSessionStarted();
            AppendLog("Python Console session restarted.");
            TxtStatus.Text = "Console session restarted.";
            await Task.CompletedTask;
        }

        private void BtnClearCache_Click(object sender, RoutedEventArgs e)
        {
            int removed = 0;
            string[] roots =
            {
                Path.GetDirectoryName(PythonPipelineService.ResolveBridgeScriptPath()) ?? "",
                ProjectPaths.Python.EngineDir
            };

            foreach (string root in roots.Where(Directory.Exists))
            {
                foreach (string dir in Directory.GetDirectories(root, "__pycache__", SearchOption.AllDirectories))
                {
                    try
                    {
                        Directory.Delete(dir, recursive: true);
                        removed++;
                    }
                    catch { }
                }
            }

            AppendLog($"Cleared {removed} __pycache__ directories.");
            TxtStatus.Text = $"Cleared {removed} cache folders.";
        }

        private void BtnExportReqs_Click(object sender, RoutedEventArgs e)
        {
            if (_allPackages.Count == 0) return;
            var dlg = new SaveFileDialog
            {
                Title = "Export Python Requirements",
                Filter = "Requirements File (*.txt)|*.txt",
                FileName = "geostudio_requirements.txt"
            };
            if (dlg.ShowDialog() == true)
            {
                var lines = _allPackages.Select(p => $"{p.Name}=={p.Version}");
                File.WriteAllLines(dlg.FileName, lines);
                AppendLog($"Exported {_allPackages.Count} packages to {dlg.FileName}");
                TxtStatus.Text = "Exported requirements.txt.";
            }
        }

        private async void BtnPipInstall_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            string pkg = TxtPackageInstall.Text.Trim();
            if (string.IsNullOrEmpty(pkg)) return;

            SetBusy(true, $"Installing {pkg}...");
            AppendLog($">>> pip install {pkg}");
            var (code, _, _) = await RunPythonCommandAsync($"-m pip install {pkg}", streamToLog: true);
            if (code == 0)
            {
                TxtPackageInstall.Clear();
                await RefreshAllAsync();
                AppendLog($"Successfully installed {pkg}.");
            }
            else
            {
                SetBusy(false, $"Failed to install {pkg}.");
            }
        }

        private async void BtnInstallWheel_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            var dlg = new OpenFileDialog
            {
                Title = "Select Local Python Wheel (.whl)",
                Filter = "Python Wheel (*.whl)|*.whl|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog() != true) return;

            SetBusy(true, $"Installing {Path.GetFileName(dlg.FileName)}...");
            AppendLog($">>> pip install \"{dlg.FileName}\"");
            var (code, _, _) = await RunPythonCommandAsync($"-m pip install \"{dlg.FileName}\"", streamToLog: true);
            if (code == 0)
            {
                await RefreshAllAsync();
                AppendLog("Offline wheel installation complete.");
            }
            else
            {
                SetBusy(false, "Wheel installation failed.");
            }
        }

        private void TxtPackageInstall_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) BtnPipInstall_Click(sender, e);
        }

        private void TxtPackageSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyPackageFilter();

        private async void BtnRefreshPackages_Click(object sender, RoutedEventArgs e)
        {
            if (!_isBusy) await LoadInstalledPackagesAsync();
        }

        private async void BtnUpdatePackage_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy || PackagesGrid.SelectedItem is not PackageRow row) return;
            SetBusy(true, $"Updating {row.Name}...");
            AppendLog($">>> pip install --upgrade {row.Name}");
            await RunPythonCommandAsync($"-m pip install --upgrade {row.Name}", streamToLog: true);
            await LoadInstalledPackagesAsync();
        }

        private async void BtnUninstallPackage_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy || PackagesGrid.SelectedItem is not PackageRow row) return;
            var confirm = MessageBox.Show(
                $"Uninstall Python package '{row.Name}'?",
                "Confirm Uninstall",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;

            SetBusy(true, $"Uninstalling {row.Name}...");
            AppendLog($">>> pip uninstall -y {row.Name}");
            await RunPythonCommandAsync($"-m pip uninstall -y {row.Name}", streamToLog: true);
            await LoadInstalledPackagesAsync();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
    }
}
