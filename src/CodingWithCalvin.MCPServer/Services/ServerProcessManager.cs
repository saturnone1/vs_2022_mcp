using System;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CodingWithCalvin.MCPServer.Dialogs;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Threading;

namespace CodingWithCalvin.MCPServer.Services;

[Export(typeof(IServerProcessManager))]
[PartCreationPolicy(CreationPolicy.Shared)]
public class ServerProcessManager : IServerProcessManager
{
    private readonly IRpcServer _rpcServer;
    private readonly SemaphoreSlim _lifecycleGate = new SemaphoreSlim(1, 1);
    private readonly object _processSync = new object();
    private readonly object _logSync = new object();
    private Process? _serverProcess;
    private string _pipeName = string.Empty;
    private StreamWriter? _logFileWriter;
    private string? _logFilePath;
    private IVsOutputWindowPane? _outputPane;
    private bool _shutdownRequested;

    public bool IsRunning
    {
        get
        {
            lock (_processSync)
            {
                return _serverProcess != null && !_serverProcess.HasExited;
            }
        }
    }
    public string? LogFilePath => _logFilePath;

    [ImportingConstructor]
    public ServerProcessManager(IRpcServer rpcServer)
    {
        _rpcServer = rpcServer;
    }

    public async Task StartAsync(ServerStartSettings settings)
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StartCoreAsync(settings).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StopAsync()
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task RestartAsync(ServerStartSettings settings)
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
            await StartCoreAsync(settings).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task ShutdownAsync()
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            _shutdownRequested = true;
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task StartCoreAsync(ServerStartSettings settings)
    {
        if (_shutdownRequested)
        {
            throw new InvalidOperationException("The MCP server manager is shutting down");
        }

        if (IsRunning)
        {
            return;
        }

        if (!settings.AllowRemoteConnections && !IsLoopbackBinding(settings.BindingAddress))
        {
            throw new InvalidOperationException(
                "Remote MCP binding is disabled because the endpoint has no authentication. " +
                "Use a loopback address or explicitly enable Allow Remote Connections in settings.");
        }

        Process? staleProcess = null;
        lock (_processSync)
        {
            if (_serverProcess != null && _serverProcess.HasExited)
            {
                staleProcess = _serverProcess;
                _serverProcess = null;
            }
        }

        staleProcess?.Dispose();

        try
        {
            InitializeLogging(settings);

            // Generate a unique pipe name for this Visual Studio instance.
            _pipeName = $"vsmcp-{Process.GetCurrentProcess().Id}";

            // Start the RPC server before the child connects.
            await _rpcServer.StartAsync(_pipeName).ConfigureAwait(false);

            var extensionDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            var serverExe = Path.Combine(extensionDir!, "Server", "CodingWithCalvin.MCPServer.Server.exe");
            if (!File.Exists(serverExe))
            {
                throw new FileNotFoundException("MCP Server executable not found", serverExe);
            }

            var arguments = $"--pipe {QuoteCommandLineArgument(_pipeName)} --parent-pid {Process.GetCurrentProcess().Id} --host {QuoteCommandLineArgument(settings.BindingAddress)} --port {settings.Port} --name {QuoteCommandLineArgument(settings.ServerName)} --log-level {QuoteCommandLineArgument(settings.LogLevel)}";
            var startInfo = new ProcessStartInfo
            {
                FileName = serverExe,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            var process = Process.Start(startInfo);
            if (process == null)
            {
                throw new InvalidOperationException("Failed to start MCP Server process");
            }

            lock (_processSync)
            {
                _serverProcess = process;
            }

            process.EnableRaisingEvents = true;
            process.Exited += OnProcessExited;

            var startupReady = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = ReadOutputAsync(process.StandardOutput, startupReady);
            _ = ReadOutputAsync(process.StandardError, startupReady);

            Log($"Server started (PID: {process.Id})");
            Log($"Binding: http://{settings.BindingAddress}:{settings.Port}");
            Log($"Log file: {_logFilePath}");

            var startupTimer = Stopwatch.StartNew();
            while (!startupReady.Task.IsCompleted && startupTimer.Elapsed < TimeSpan.FromSeconds(15))
            {
                if (process.HasExited)
                {
                    throw new InvalidOperationException($"MCP Server process exited during startup with code {process.ExitCode}");
                }

                await Task.WhenAny(startupReady.Task, Task.Delay(50)).ConfigureAwait(false);
            }

            if (!startupReady.Task.IsCompleted)
            {
                throw new TimeoutException("MCP Server did not become ready within 15 seconds");
            }

            if (process.HasExited)
            {
                throw new InvalidOperationException($"MCP Server process exited during startup with code {process.ExitCode}");
            }

            Log("Server is ready");
        }
        catch (Exception ex)
        {
            Log($"Server startup failed: {ex.Message}");
            try
            {
                await StopCoreAsync().ConfigureAwait(false);
            }
            catch (Exception cleanupException)
            {
                Log($"Server startup cleanup failed: {cleanupException.Message}");
            }

            throw;
        }
    }

    private async Task StopCoreAsync()
    {
        Process? process;
        lock (_processSync)
        {
            process = _serverProcess;
        }

        try
        {
            if (process != null)
            {
                // Unsubscribe from Exited event to prevent duplicate logging
                process.Exited -= OnProcessExited;

                if (!process.HasExited)
                {
                    Log("Stopping server...");

                    // RequestShutdownAsync has its own bounded timeout.
                    if (_rpcServer.IsConnected)
                    {
                        await _rpcServer.RequestShutdownAsync().ConfigureAwait(false);
                    }

                    var exited = await Task.Run(() => process.WaitForExit(3000)).ConfigureAwait(false);
                    if (!exited)
                    {
                        Log("Graceful shutdown timed out; forcing server termination...");
                        process.Kill();
                        exited = await Task.Run(() => process.WaitForExit(2000)).ConfigureAwait(false);
                        if (!exited)
                        {
                            throw new TimeoutException("MCP Server process did not terminate after it was killed");
                        }
                    }
                }

                Log($"Server stopped (Code: {process.ExitCode})");
            }
        }
        finally
        {
            lock (_processSync)
            {
                if (ReferenceEquals(_serverProcess, process))
                {
                    _serverProcess = null;
                }
            }

            try
            {
                process?.Dispose();
                await _rpcServer.StopAsync().ConfigureAwait(false);
            }
            finally
            {
                // Always close the log even if RPC cleanup reports a failure.
                lock (_logSync)
                {
                    _logFileWriter?.Dispose();
                    _logFileWriter = null;
                }
            }
        }
    }

    private void InitializeLogging(ServerStartSettings settings)
    {
        // Create log file in temp directory (daily rotation)
        try
        {
            var logDir = SettingsDialogPage.LogFolderPath;
            Directory.CreateDirectory(logDir);

            var date = DateTime.Now.ToString("yyyy-MM-dd");
            _logFilePath = Path.Combine(logDir, $"server_{date}_{Process.GetCurrentProcess().Id}.log");
            lock (_logSync)
            {
                _logFileWriter?.Dispose();
                _logFileWriter = new StreamWriter(_logFilePath, append: true) { AutoFlush = true };
            }

            // Clean up old log files (fire and forget to not block startup)
            var retentionDays = settings.LogRetentionDays;
            Task.Run(() => CleanupOldLogFiles(logDir, retentionDays));
        }
        catch
        {
            // File logging will be unavailable, but continue anyway
            _logFilePath = null;
            _logFileWriter = null;
        }

        // Use output pane passed from UI thread
        _outputPane = settings.OutputPane;

        Log($"=== MCP Server Log Started {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");
    }

    private void CleanupOldLogFiles(string logDir, int retentionDays)
    {
        if (retentionDays <= 0)
        {
            return; // Keep all logs
        }

        try
        {
            var cutoffDate = DateTime.Now.AddDays(-retentionDays);
            var logFiles = Directory.GetFiles(logDir, "server_*.log");

            foreach (var file in logFiles)
            {
                var fileInfo = new FileInfo(file);
                if (fileInfo.LastWriteTime < cutoffDate)
                {
                    try
                    {
                        fileInfo.Delete();
                    }
                    catch
                    {
                        // Ignore individual file deletion errors
                    }
                }
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    private async Task ReadOutputAsync(StreamReader reader, TaskCompletionSource<bool> startupReady)
    {
        try
        {
            while (true)
            {
                var line = await reader.ReadLineAsync();
                if (line == null)
                {
                    break;
                }

                if (line.Length > 0)
                {
                    if (string.Equals(line, "VSMCP_READY", StringComparison.Ordinal))
                    {
                        startupReady.TrySetResult(true);
                        continue;
                    }

                    Log($"[SERVER] {line}");
                }
            }
        }
        catch
        {
            // Stream closed, ignore
        }
    }

    private static string QuoteCommandLineArgument(string value)
    {
        var result = new StringBuilder(value.Length + 2);
        result.Append('"');

        var backslashCount = 0;
        foreach (var character in value)
        {
            if (character == '\\')
            {
                backslashCount++;
                continue;
            }

            if (character == '"')
            {
                result.Append('\\', backslashCount * 2 + 1);
                result.Append('"');
                backslashCount = 0;
                continue;
            }

            result.Append('\\', backslashCount);
            result.Append(character);
            backslashCount = 0;
        }

        result.Append('\\', backslashCount * 2);
        result.Append('"');
        return result.ToString();
    }

    private static bool IsLoopbackBinding(string bindingAddress)
    {
        if (string.Equals(bindingAddress, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var normalizedAddress = bindingAddress.Trim().Trim('[', ']');
        return IPAddress.TryParse(normalizedAddress, out var address) && IPAddress.IsLoopback(address);
    }

    private void Log(string message)
    {
        var timestamp = DateTime.Now.ToString("HH:mm:ss.fff");
        var logLine = $"[{timestamp}] {message}";

        // Write to file
        try
        {
            lock (_logSync)
            {
                _logFileWriter?.WriteLine(logLine);
            }
        }
        catch
        {
            // Ignore file write errors
        }

        // Write to output pane (OutputStringThreadSafe is thread-safe, no main thread needed)
        try
        {
            _outputPane?.OutputStringThreadSafe(logLine + Environment.NewLine);
        }
        catch
        {
            // Ignore output pane errors
        }
    }

    private void OnProcessExited(object? sender, EventArgs e)
    {
        // Use sender to get exit code - don't modify _serverProcess here to avoid race conditions
        var exitCode = (sender as Process)?.ExitCode;
        Log($"Server process exited (Code: {exitCode})");
    }
}
