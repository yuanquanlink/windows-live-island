using System.Diagnostics;
using System.Windows.Threading;

namespace LiveIsland.Probe;

public enum AgentTaskState
{
    Running,
    Attention,
    Question,
    Complete,
    Error
}

public sealed record AgentTaskSnapshot(
    string AgentName,
    AgentTaskState State,
    string Summary,
    DateTimeOffset UpdatedAt,
    int ProcessCount,
    string? ReturnCommand);

public sealed class AgentStatusMonitor : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<string, AgentTaskSnapshot> _snapshots = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public AgentStatusMonitor()
    {
        _timer.Tick += (_, _) => Poll();
    }

    public event EventHandler<AgentTaskSnapshot>? StateChanged;

    public IReadOnlyCollection<AgentTaskSnapshot> Current => _snapshots.Values;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Poll();
        _timer.Start();
    }

    private void Poll()
    {
        if (_disposed)
        {
            return;
        }

        foreach (var descriptor in AgentDescriptors)
        {
            var processCount = CountProcesses(descriptor.ProcessNames);
            var snapshot = new AgentTaskSnapshot(
                descriptor.DisplayName,
                processCount > 0 ? AgentTaskState.Running : AgentTaskState.Complete,
                processCount > 0 ? "任务仍在后台运行" : "当前没有运行中的任务",
                DateTimeOffset.Now,
                processCount,
                descriptor.ReturnCommand);

            if (!_snapshots.TryGetValue(descriptor.DisplayName, out var previous) ||
                previous.State != snapshot.State || previous.ProcessCount != snapshot.ProcessCount)
            {
                _snapshots[descriptor.DisplayName] = snapshot;
                StateChanged?.Invoke(this, snapshot);
            }
        }
    }

    private static int CountProcesses(IReadOnlySet<string> processNames)
    {
        var count = 0;
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (processNames.Contains(process.ProcessName))
                {
                    count++;
                }
            }
            catch
            {
                // A process may exit while the snapshot is being read.
            }
            finally
            {
                process.Dispose();
            }
        }

        return count;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
    }

    private sealed record AgentDescriptor(
        string DisplayName,
        IReadOnlySet<string> ProcessNames,
        string ReturnCommand);

    private static readonly AgentDescriptor[] AgentDescriptors =
    [
        new("Codex", new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Codex" }, "codex"),
        new("Claude Code", new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "claude", "claude-code" }, "claude")
    ];
}
