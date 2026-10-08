using System.Diagnostics;
using System.IO;

namespace LiveIsland.Probe;

public sealed record WechatUnreadSignal(DateTimeOffset DetectedAt, int RedSampleCount);

public sealed class WechatTaskbarMonitor : IDisposable
{
    private Process? _helperProcess;
    private bool _helperStarted;
    private bool _disposed;
    private int _signalCount;

    public event EventHandler<WechatUnreadSignal>? UnreadDetected;
    public event EventHandler? DiagnosticChanged;

    public string LastDiagnostic { get; private set; } = "Not started";

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var scriptPath = Path.Combine(AppContext.BaseDirectory, "wechat-monitor.ps1");
        var windowsPowerShell = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32",
            "WindowsPowerShell",
            "v1.0",
            "powershell.exe");

        if (!File.Exists(scriptPath) || !File.Exists(windowsPowerShell))
        {
            SetDiagnostic("Helper unavailable");
            return;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = windowsPowerShell,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-STA");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(scriptPath);
        startInfo.ArgumentList.Add("-ParentProcessId");
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString());

        _helperProcess = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        _helperProcess.OutputDataReceived += HelperProcess_OutputDataReceived;
        _helperProcess.Exited += HelperProcess_Exited;

        try
        {
            SetDiagnostic("Starting helper");
            _helperProcess.Start();
            _helperStarted = true;
            _helperProcess.BeginOutputReadLine();
            _helperProcess.BeginErrorReadLine();
        }
        catch
        {
            SetDiagnostic("Helper could not start");
        }
    }

    private void HelperProcess_OutputDataReceived(object sender, DataReceivedEventArgs e)
    {
        if (_disposed || string.IsNullOrWhiteSpace(e.Data))
        {
            return;
        }

        var fields = e.Data.Split('|');
        if (fields.Length >= 2 && string.Equals(fields[0], "STATUS", StringComparison.Ordinal))
        {
            SetDiagnostic(fields.Length >= 3 ? $"{fields[1]}; red samples={fields[2]}" : fields[1]);
            return;
        }

        if (fields.Length != 3 || !string.Equals(fields[0], "UNREAD", StringComparison.Ordinal) ||
            !long.TryParse(fields[1], out var unixTimeMilliseconds) ||
            !int.TryParse(fields[2], out var redSampleCount))
        {
            return;
        }

        var signalCount = Interlocked.Increment(ref _signalCount);
        SetDiagnostic($"Active; signals={signalCount}; red samples={redSampleCount}");
        UnreadDetected?.Invoke(this, new WechatUnreadSignal(
            DateTimeOffset.FromUnixTimeMilliseconds(unixTimeMilliseconds),
            redSampleCount));
    }

    private void HelperProcess_Exited(object? sender, EventArgs e)
    {
        if (!_disposed)
        {
            SetDiagnostic("Helper stopped; restart the app to retry");
        }
    }

    private void SetDiagnostic(string diagnostic)
    {
        if (string.Equals(LastDiagnostic, diagnostic, StringComparison.Ordinal))
        {
            return;
        }

        LastDiagnostic = diagnostic;
        DiagnosticChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_helperProcess is not null)
        {
            _helperProcess.OutputDataReceived -= HelperProcess_OutputDataReceived;
            _helperProcess.Exited -= HelperProcess_Exited;
            if (_helperStarted && !_helperProcess.HasExited)
            {
                _helperProcess.Kill(entireProcessTree: true);
            }

            _helperProcess.Dispose();
            _helperProcess = null;
        }
    }
}
