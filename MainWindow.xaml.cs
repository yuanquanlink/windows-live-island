using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LiveIsland.Probe;

public partial class MainWindow : Window
{
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int GwlExStyle = -20;

    private readonly List<NotificationPayload> _queue = [];
    private readonly List<NotificationPayload> _history = [];
    private readonly DispatcherTimer _dismissTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly PrivacyStateMonitor _privacyMonitor = new();
    private readonly AgentStatusMonitor _agentStatusMonitor = new();
    private readonly AgentEventMonitor _agentEventMonitor = new();
    private readonly LiveIslandSettingsStore _settingsStore = new();
    private readonly WechatOcrPreviewService _wechatOcrPreviewService = new();
    private NotificationListenerService? _notificationListener;
    private WechatTaskbarMonitor? _wechatTaskbarMonitor;
    private NotificationPayload? _currentNotification;
    private bool _manualPrivacyPreview;
    private NotificationAccessState _notificationAccessState = NotificationAccessState.Unavailable;
    private string _notificationDiagnostic = "Not started";
    private LiveIslandSettings _settings = new();
    private bool _overviewOpen;

    public MainWindow()
    {
        InitializeComponent();
        _dismissTimer.Tick += (_, _) => DismissCurrent();
        _privacyMonitor.PrivacyStateChanged += PrivacyMonitor_PrivacyStateChanged;
        _agentStatusMonitor.StateChanged += AgentStatusMonitor_StateChanged;
        _agentEventMonitor.EventReceived += AgentEventMonitor_EventReceived;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyNonActivatingWindowStyle();
        PositionAtTopCenter();
        _settings = _settingsStore.Load();
        WechatOcrPreviewMenuItem.IsChecked = _settings.WechatOcrPreviewEnabled;
        DoNotDisturbMenuItem.IsChecked = _settings.DoNotDisturbEnabled;

        var arguments = Environment.GetCommandLineArgs();
        var snapshotIndex = Array.IndexOf(arguments, "--snapshot");
        if (snapshotIndex >= 0 && snapshotIndex + 1 < arguments.Length)
        {
            EnqueueNotification(new NotificationPayload(
                "微信",
                "张三",
                "下午的会议改到三点，可以吗？",
                DateTimeOffset.Now,
                "Tencent.WeChat"));
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            SaveSnapshot(arguments[snapshotIndex + 1]);
            Close();
            return;
        }

        var overviewSnapshotIndex = Array.IndexOf(arguments, "--overview-snapshot");
        if (overviewSnapshotIndex >= 0 && overviewSnapshotIndex + 1 < arguments.Length)
        {
            var now = DateTimeOffset.Now;
            EnqueueNotification(new NotificationPayload("Claude Code", "需要批准", "本地演示：等待你确认一次工具调用。", now, "agent:Claude", AgentTaskState.Attention, "claude"));
            EnqueueNotification(new NotificationPayload("微信", "张三", "下午的会议改到三点，可以吗？", now.AddSeconds(-1), "Tencent.Weixin.Taskbar"));
            EnqueueNotification(new NotificationPayload("Codex", "任务已完成", "本地演示：结果已经准备好。", now.AddSeconds(-2), "agent:Codex", AgentTaskState.Complete, "codex"));
            ShowOverview();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            SaveSnapshot(arguments[overviewSnapshotIndex + 1]);
            Close();
            return;
        }

        var ocrSelfTestIndex = Array.IndexOf(arguments, "--ocr-self-test");
        if (ocrSelfTestIndex >= 0 && ocrSelfTestIndex + 1 < arguments.Length)
        {
            var preview = await _wechatOcrPreviewService.TryCapturePreviewAsync();
            // This diagnostic intentionally contains no contact name or message text.
            File.WriteAllLines(arguments[ocrSelfTestIndex + 1],
            [
                $"Succeeded={preview is not null}",
                $"Diagnostic={_wechatOcrPreviewService.LastDiagnostic}",
                $"RecordedAt={DateTimeOffset.Now:O}"
            ]);
            Close();
            return;
        }

        _privacyMonitor.Start(this);
        await StartNotificationListenerAsync();
        StartWechatTaskbarMonitor();
        _agentStatusMonitor.Start();
        _agentEventMonitor.Start();
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _dismissTimer.Stop();
        _notificationListener?.Dispose();
        _wechatTaskbarMonitor?.Dispose();
        _agentStatusMonitor.Dispose();
        _agentEventMonitor.Dispose();
        _privacyMonitor.Dispose();
    }

    private async Task StartNotificationListenerAsync()
    {
        _notificationListener?.Dispose();
        _notificationListener = new NotificationListenerService();
        _notificationListener.NotificationReceived += NotificationListener_NotificationReceived;

        _notificationAccessState = await _notificationListener.StartAsync();
        _notificationDiagnostic = _notificationListener.LastDiagnostic;
        WriteRuntimeDiagnostic();
        StatusDot.Fill = _notificationAccessState switch
        {
            NotificationAccessState.Allowed => new SolidColorBrush(Color.FromRgb(98, 211, 144)),
            NotificationAccessState.Denied => new SolidColorBrush(Color.FromRgb(235, 100, 100)),
            _ => new SolidColorBrush(Color.FromRgb(232, 184, 91))
        };

        if (_notificationAccessState != NotificationAccessState.Allowed)
        {
            EnqueueNotification(new NotificationPayload(
                "Live Island",
                "通知权限尚未开启",
                "右键胶囊可重新申请权限；模拟通知仍可使用。",
                DateTimeOffset.Now,
                null));
        }
    }

    private void StartWechatTaskbarMonitor()
    {
        _wechatTaskbarMonitor?.Dispose();
        _wechatTaskbarMonitor = new WechatTaskbarMonitor();
        _wechatTaskbarMonitor.UnreadDetected += WechatTaskbarMonitor_UnreadDetected;
        _wechatTaskbarMonitor.DiagnosticChanged += WechatTaskbarMonitor_DiagnosticChanged;
        _wechatTaskbarMonitor.Start();
        WriteRuntimeDiagnostic();
    }

    private async void WechatTaskbarMonitor_UnreadDetected(object? sender, WechatUnreadSignal signal)
    {
        WechatOcrPreview? preview = null;
        if (_settings.WechatOcrPreviewEnabled && !_privacyMonitor.IsPrivate)
        {
            preview = await _wechatOcrPreviewService.TryCapturePreviewAsync();
        }

        await Dispatcher.InvokeAsync(() => EnqueueNotification(new NotificationPayload(
            "微信",
            preview?.Title ?? "新消息",
            preview?.Body ?? "打开微信查看",
            signal.DetectedAt,
            "Tencent.Weixin.Taskbar")));
        WriteRuntimeDiagnostic();
    }

    private void WechatTaskbarMonitor_DiagnosticChanged(object? sender, EventArgs e)
    {
        Dispatcher.InvokeAsync(WriteRuntimeDiagnostic);
    }

    private void AgentStatusMonitor_StateChanged(object? sender, AgentTaskSnapshot snapshot)
    {
        if (snapshot.State == AgentTaskState.Complete)
        {
            return;
        }

        EnqueueNotification(new NotificationPayload(
            snapshot.AgentName,
            GetAgentStateLabel(snapshot.State),
            snapshot.Summary,
            snapshot.UpdatedAt,
            $"agent:{snapshot.AgentName}",
            snapshot.State,
            snapshot.ReturnCommand));
    }

    private void AgentEventMonitor_EventReceived(object? sender, AgentTaskSnapshot snapshot)
    {
        EnqueueNotification(new NotificationPayload(
            snapshot.AgentName,
            GetAgentStateLabel(snapshot.State),
            snapshot.Summary,
            snapshot.UpdatedAt,
            $"agent:{snapshot.AgentName}",
            snapshot.State,
            snapshot.ReturnCommand));
    }

    private void NotificationListener_NotificationReceived(object? sender, NotificationPayload payload)
    {
        Dispatcher.InvokeAsync(() => EnqueueNotification(payload));
    }

    private void EnqueueNotification(NotificationPayload payload)
    {
        Remember(payload);
        if (_settings.DoNotDisturbEnabled && GetPriority(payload) < NotificationPriority.Attention)
        {
            UpdateIdleBadge();
            WriteRuntimeDiagnostic();
            return;
        }

        _queue.Add(payload);
        _queue.Sort((left, right) => GetPriority(right).CompareTo(GetPriority(left)));
        UpdateIdleBadge();
        if (_overviewOpen)
        {
            RenderOverview();
            return;
        }

        if (_currentNotification is null)
        {
            ShowNextNotification();
        }
        else
        {
            UpdateQueueIndicator();
        }
    }

    private void ShowNextNotification()
    {
        _dismissTimer.Stop();
        if (_queue.Count == 0)
        {
            _currentNotification = null;
            ShowIdle();
            return;
        }

        var payload = _queue[0];
        _queue.RemoveAt(0);

        _currentNotification = payload;
        if (_manualPrivacyPreview || _privacyMonitor.IsPrivate)
        {
            ShowPrivate(payload);
        }
        else
        {
            ShowMessage(payload);
        }

        UpdateQueueIndicator();
        UpdateIdleBadge();
        _dismissTimer.Start();
    }

    private void ShowIdle()
    {
        ResizeIsland(_history.Count > 0 ? 126 : 96, 28);
        IdlePanel.Visibility = Visibility.Visible;
        MessagePanel.Visibility = Visibility.Collapsed;
        PrivatePanel.Visibility = Visibility.Collapsed;
        OverviewPanel.Visibility = Visibility.Collapsed;
        _overviewOpen = false;
        UpdateIdleBadge();
    }

    private void ShowMessage(NotificationPayload payload)
    {
        ResizeIsland(420, 96);
        IdlePanel.Visibility = Visibility.Collapsed;
        PrivatePanel.Visibility = Visibility.Collapsed;
        MessagePanel.Visibility = Visibility.Visible;
        OverviewPanel.Visibility = Visibility.Collapsed;

        AppNameText.Text = payload.AppName;
        TimeText.Text = payload.CreatedAt.LocalDateTime.ToString("HH:mm");
        TitleText.Text = string.IsNullOrWhiteSpace(payload.Title) ? payload.AppName : payload.Title;
        BodyText.Text = payload.Body;
        StateText.Text = payload.AgentState is null ? string.Empty : GetAgentStateLabel(payload.AgentState.Value);
        AppIconText.Text = GetAppInitial(payload.AppName);
        AppIconBackground.Background = GetAppBrush(payload.AppName);
    }

    private void ShowPrivate(NotificationPayload payload)
    {
        ResizeIsland(264, 58);
        IdlePanel.Visibility = Visibility.Collapsed;
        MessagePanel.Visibility = Visibility.Collapsed;
        PrivatePanel.Visibility = Visibility.Visible;
        OverviewPanel.Visibility = Visibility.Collapsed;
        PrivateSourceText.Text = $"{payload.AppName} · 1 条新消息";
        PrivateIconText.Text = GetAppInitial(payload.AppName);
    }

    private void ResizeIsland(double width, double height)
    {
        Width = width;
        Height = height;
        PositionAtTopCenter();
    }

    private void DismissCurrent()
    {
        if (_overviewOpen)
        {
            ShowIdle();
            return;
        }

        _manualPrivacyPreview = false;
        _currentNotification = null;
        ShowNextNotification();
    }

    private void UpdateQueueIndicator()
    {
        if (_queue.Count > 0)
        {
            QueueButton.Content = $"+{_queue.Count}";
            QueueButton.Visibility = Visibility.Visible;
            CloseButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            QueueButton.Visibility = Visibility.Collapsed;
            CloseButton.Visibility = Visibility.Visible;
        }
    }

    private void Remember(NotificationPayload payload)
    {
        _history.Insert(0, payload);
        if (_history.Count > 40)
        {
            _history.RemoveRange(40, _history.Count - 40);
        }
    }

    private void UpdateIdleBadge()
    {
        var attention = _history.Count(payload => GetPriority(payload) >= NotificationPriority.Attention && payload.CreatedAt > DateTimeOffset.Now.AddHours(-4));
        var pending = _queue.Count + (_currentNotification is null ? 0 : 1);
        var text = attention > 0 ? $"!{attention}" : pending > 0 ? pending.ToString() : _history.Count > 0 ? _history.Count.ToString() : string.Empty;
        IdleCountBadge.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        IdleCountText.Text = text;
    }

    private void OpenOverview_Click(object sender, RoutedEventArgs e) => ShowOverview();

    private void IdlePanel_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => ShowOverview();

    private void CloseOverview_Click(object sender, RoutedEventArgs e) => ShowIdle();

    private void ShowOverview()
    {
        if (_privacyMonitor.IsPrivate)
        {
            ShowIdle();
            return;
        }

        _dismissTimer.Stop();
        _overviewOpen = true;
        ResizeIsland(500, 326);
        IdlePanel.Visibility = Visibility.Collapsed;
        MessagePanel.Visibility = Visibility.Collapsed;
        PrivatePanel.Visibility = Visibility.Collapsed;
        OverviewPanel.Visibility = Visibility.Visible;
        RenderOverview();
    }

    private void RenderOverview()
    {
        OverviewList.Children.Clear();
        var activeAgents = _agentStatusMonitor.Current.Count(snapshot => snapshot.State != AgentTaskState.Complete);
        var attention = _history.Count(payload => GetPriority(payload) >= NotificationPriority.Attention);
        OverviewSummaryText.Text = attention > 0 ? $"{attention} 项需要处理 · {activeAgents} 个 Agent 运行" : $"{activeAgents} 个 Agent 运行 · { _history.Count } 条动态";

        foreach (var payload in _history.Take(8))
        {
            var priority = GetPriority(payload);
            var card = new Border
            {
                Background = new SolidColorBrush(priority >= NotificationPriority.Attention ? Color.FromRgb(49, 39, 35) : Color.FromRgb(37, 42, 47)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 7),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var icon = new Border { Width = 25, Height = 25, CornerRadius = new CornerRadius(6), Background = GetAppBrush(payload.AppName), VerticalAlignment = VerticalAlignment.Top };
            icon.Child = new TextBlock { Text = GetAppInitial(payload.AppName), Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var text = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
            text.Children.Add(new TextBlock { Text = $"{payload.AppName} · {GetPriorityLabel(priority)} · {payload.CreatedAt.LocalDateTime:HH:mm}", Foreground = new SolidColorBrush(Color.FromRgb(173, 181, 187)), FontSize = 10 });
            text.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(payload.Title) ? payload.AppName : payload.Title, Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = payload.Body, Foreground = new SolidColorBrush(Color.FromRgb(220, 224, 227)), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 18 });
            row.Children.Add(icon);
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            card.Child = row;
            card.MouseLeftButtonUp += (_, _) => OpenPayloadSource(payload);
            OverviewList.Children.Add(card);
        }

        if (_history.Count == 0)
        {
            OverviewList.Children.Add(new TextBlock { Text = "还没有新的动态", Foreground = new SolidColorBrush(Color.FromRgb(173, 181, 187)), FontSize = 13, Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
        }
    }

    private void PrivacyMonitor_PrivacyStateChanged(object? sender, bool isPrivate)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (isPrivate && _overviewOpen)
            {
                ShowIdle();
                return;
            }

            if (_currentNotification is null)
            {
                return;
            }

            if (isPrivate)
            {
                ShowPrivate(_currentNotification);
            }
            else if (!_manualPrivacyPreview)
            {
                ShowMessage(_currentNotification);
                UpdateQueueIndicator();
            }
        });
    }

    private void Window_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e) => _dismissTimer.Stop();

    private void Window_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_currentNotification is not null)
        {
            _dismissTimer.Start();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => DismissCurrent();

    private void MessagePanel_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_currentNotification is not { } payload)
        {
            return;
        }

        OpenPayloadSource(payload);
    }

    private static void OpenPayloadSource(NotificationPayload payload)
    {
        if (payload.ReturnCommand is not { Length: > 0 } command)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c start \"\" {command}",
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch
        {
            // Returning to a terminal is best effort and must not affect notifications.
        }
    }

    private void QueueButton_Click(object sender, RoutedEventArgs e) => DismissCurrent();

    private void DoNotDisturb_Click(object sender, RoutedEventArgs e)
    {
        _settings.DoNotDisturbEnabled = DoNotDisturbMenuItem.IsChecked;
        _settingsStore.Save(_settings);
        UpdateIdleBadge();
        WriteRuntimeDiagnostic();
    }

    private void SimulateMessage_Click(object sender, RoutedEventArgs e)
    {
        EnqueueNotification(new NotificationPayload(
            "微信",
            "张三",
            "下午的会议改到三点，可以吗？",
            DateTimeOffset.Now,
            "Tencent.WeChat"));
    }

    private void SimulateQueue_Click(object sender, RoutedEventArgs e)
    {
        var now = DateTimeOffset.Now;
        EnqueueNotification(new NotificationPayload("Microsoft Edge", "GitHub", "构建已完成，可以查看部署结果。", now, null));
        EnqueueNotification(new NotificationPayload("QQ", "项目讨论群", "新版本的页面已经上传。", now.AddSeconds(1), null));
        EnqueueNotification(new NotificationPayload("Windows", "系统通知", "设备已成功连接。", now.AddSeconds(2), null));
    }

    private void SimulatePrivacy_Click(object sender, RoutedEventArgs e)
    {
        _manualPrivacyPreview = true;
        EnqueueNotification(new NotificationPayload("微信", "李明", "这是一条不会在隐私模式中显示的正文。", DateTimeOffset.Now, null));
    }

    private void SimulateAgentStates_Click(object sender, RoutedEventArgs e)
    {
        var now = DateTimeOffset.Now;
        EnqueueNotification(new NotificationPayload("Codex", "任务运行中", "后台任务正在继续执行。", now, "agent:Codex", AgentTaskState.Running, "codex"));
        EnqueueNotification(new NotificationPayload("Claude Code", "需要批准", "任务正在等待你的确认。", now.AddSeconds(1), "agent:Claude Code", AgentTaskState.Attention, "claude"));
        EnqueueNotification(new NotificationPayload("Codex", "任务完成", "结果已准备好，可以回到原会话。", now.AddSeconds(2), "agent:Codex", AgentTaskState.Complete, "codex"));
    }

    private void WechatOcrPreview_Click(object sender, RoutedEventArgs e)
    {
        _settings.WechatOcrPreviewEnabled = WechatOcrPreviewMenuItem.IsChecked;
        _settingsStore.Save(_settings);
        WriteRuntimeDiagnostic();
    }

    private async void TestWechatOcrPreview_Click(object sender, RoutedEventArgs e)
    {
        if (!_settings.WechatOcrPreviewEnabled)
        {
            EnqueueNotification(new NotificationPayload(
                "微信正文预览",
                "请先启用本地 OCR",
                "右键 Island，勾选“启用微信正文预览”。",
                DateTimeOffset.Now,
                null));
            return;
        }

        if (_privacyMonitor.IsPrivate)
        {
            EnqueueNotification(new NotificationPayload(
                "微信正文预览",
                "隐私模式已开启",
                "锁屏、全屏或隐私模式下不会识别或显示正文。",
                DateTimeOffset.Now,
                null));
            return;
        }

        var preview = await _wechatOcrPreviewService.TryCapturePreviewAsync();
        EnqueueNotification(new NotificationPayload(
            "微信",
            preview?.Title ?? "未能识别可见内容",
            preview?.Body ?? "请保持微信窗口可见、未最小化后重试。",
            DateTimeOffset.Now,
            "Tencent.Weixin.Taskbar"));
        WriteRuntimeDiagnostic();
    }

    private async void RequestAccess_Click(object sender, RoutedEventArgs e) => await StartNotificationListenerAsync();

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void IslandShell_ContextMenuOpening(object sender, ContextMenuEventArgs e) => _dismissTimer.Stop();

    private static string GetAgentStateLabel(AgentTaskState state) => state switch
    {
        AgentTaskState.Running => "运行中",
        AgentTaskState.Attention => "需要处理",
        AgentTaskState.Question => "等待回答",
        AgentTaskState.Complete => "已完成",
        AgentTaskState.Error => "发生异常",
        _ => "状态"
    };

    private static NotificationPriority GetPriority(NotificationPayload payload) => payload.AgentState switch
    {
        AgentTaskState.Error => NotificationPriority.Urgent,
        AgentTaskState.Attention or AgentTaskState.Question => NotificationPriority.Attention,
        AgentTaskState.Complete => NotificationPriority.Normal,
        AgentTaskState.Running => NotificationPriority.Passive,
        _ => NotificationPriority.Normal
    };

    private static string GetPriorityLabel(NotificationPriority priority) => priority switch
    {
        NotificationPriority.Urgent => "异常",
        NotificationPriority.Attention => "需处理",
        NotificationPriority.Passive => "后台",
        _ => "通知"
    };

    private static string GetAppInitial(string appName)
    {
        if (string.IsNullOrWhiteSpace(appName))
        {
            return "?";
        }

        return appName.Trim()[0].ToString();
    }

    private static Brush GetAppBrush(string appName)
    {
        if (appName.Contains("微信", StringComparison.OrdinalIgnoreCase) ||
            appName.Contains("WeChat", StringComparison.OrdinalIgnoreCase))
        {
            return new SolidColorBrush(Color.FromRgb(26, 173, 25));
        }

        if (appName.Contains("Edge", StringComparison.OrdinalIgnoreCase) ||
            appName.Contains("Chrome", StringComparison.OrdinalIgnoreCase))
        {
            return new SolidColorBrush(Color.FromRgb(22, 119, 210));
        }

        return new SolidColorBrush(Color.FromRgb(79, 91, 102));
    }

    private void PositionAtTopCenter()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Left + (workArea.Width - Width) / 2;
        Top = workArea.Top + 12;
    }

    private void SaveSnapshot(string path)
    {
        IslandShell.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(IslandShell);
        var width = Math.Max(1, (int)Math.Ceiling(IslandShell.ActualWidth * dpi.DpiScaleX));
        var height = Math.Max(1, (int)Math.Ceiling(IslandShell.ActualHeight * dpi.DpiScaleY));
        var bitmap = new RenderTargetBitmap(width, height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bitmap.Render(IslandShell);

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private void WriteRuntimeDiagnostic()
    {
        var diagnosticsDirectory = LocalAppDataPaths.DataDirectory;
        Directory.CreateDirectory(diagnosticsDirectory);
        var path = Path.Combine(diagnosticsDirectory, "runtime-status.txt");
        File.WriteAllLines(path,
        [
            $"RecordedAt={DateTimeOffset.Now:O}",
            $"State={_notificationAccessState}",
            $"Diagnostic={_notificationDiagnostic}",
            $"WechatAdapter={(_wechatTaskbarMonitor is null ? "NotStarted" : "Active")}",
            $"WechatDiagnostic={_wechatTaskbarMonitor?.LastDiagnostic ?? "Not started"}",
            $"WechatOcrPreview={(_settings.WechatOcrPreviewEnabled ? "Enabled" : "Disabled")}",
            $"WechatOcrDiagnostic={_wechatOcrPreviewService.LastDiagnostic}",
            $"DoNotDisturb={_settings.DoNotDisturbEnabled}",
            $"InMemoryHistory={_history.Count}",
            $"AgentEvents={_agentEventMonitor.EventPath}"
        ]);
    }

    private void ApplyNonActivatingWindowStyle()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var currentStyle = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        SetWindowLongPtr(handle, GwlExStyle, new IntPtr(currentStyle | WsExNoActivate | WsExToolWindow));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr newStyle);
}
