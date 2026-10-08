using System.Text.Json;
using System.IO;
using System.Windows.Threading;

namespace LiveIsland.Probe;

public sealed class AgentEventMonitor : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly string _eventPath;
    private long _readOffset;
    private bool _disposed;

    public AgentEventMonitor()
    {
        var directory = LocalAppDataPaths.DataDirectory;
        Directory.CreateDirectory(directory);
        _eventPath = Path.Combine(directory, "agent-events.jsonl");
    }

    public event EventHandler<AgentTaskSnapshot>? EventReceived;

    public string EventPath => _eventPath;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _readOffset = new FileInfo(_eventPath).Exists ? new FileInfo(_eventPath).Length : 0;
        _timer.Tick += Timer_Tick;
        _timer.Start();
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        if (_disposed || !File.Exists(_eventPath))
        {
            return;
        }

        try
        {
            using var stream = new FileStream(_eventPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length < _readOffset)
            {
                _readOffset = 0;
            }

            stream.Seek(_readOffset, SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                _readOffset = stream.Position;
                if (line.Length is 0 or > 8192)
                {
                    continue;
                }

                TryPublish(line);
            }
        }
        catch (IOException)
        {
            // The writer may still be flushing the current event.
        }
        catch (UnauthorizedAccessException)
        {
            // Local event input is optional and may be unavailable in restricted profiles.
        }
    }

    private void TryPublish(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            var agent = ReadBoundedString(root, "agent", 80);
            var stateText = ReadBoundedString(root, "state", 24);
            var summary = ReadBoundedString(root, "summary", 240);
            var returnCommand = ReadBoundedString(root, "returnCommand", 120);
            if (string.IsNullOrWhiteSpace(agent) || !Enum.TryParse<AgentTaskState>(stateText, true, out var state))
            {
                return;
            }

            var updatedAt = DateTimeOffset.Now;
            if (root.TryGetProperty("updatedAt", out var timestamp) &&
                timestamp.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(timestamp.GetString(), out var parsed))
            {
                updatedAt = parsed;
            }

            EventReceived?.Invoke(this, new AgentTaskSnapshot(
                agent,
                state,
                string.IsNullOrWhiteSpace(summary) ? GetDefaultSummary(state) : summary,
                updatedAt,
                1,
                returnCommand));
        }
        catch (JsonException)
        {
            // Ignore incomplete or malformed lines without interrupting later events.
        }
    }

    private static string ReadBoundedString(JsonElement root, string property, int maxLength)
    {
        if (!root.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        var text = value.GetString()?.Trim() ?? string.Empty;
        return text.Length <= maxLength ? text : text[..maxLength];
    }

    private static string GetDefaultSummary(AgentTaskState state) => state switch
    {
        AgentTaskState.Running => "任务正在后台运行",
        AgentTaskState.Attention => "任务需要你的处理",
        AgentTaskState.Question => "任务正在等待你的回答",
        AgentTaskState.Complete => "任务已完成",
        AgentTaskState.Error => "任务发生异常",
        _ => "任务状态已更新"
    };

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _timer.Tick -= Timer_Tick;
    }
}
