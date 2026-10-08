using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace LiveIsland.Probe;

public sealed record WechatOcrPreview(string Title, string Body, DateTimeOffset CapturedAt);

/// <summary>
/// Opt-in, in-memory preview of the visible WeChat conversation list. It does not
/// use the WeChat database, inject into WeChat, save screenshots, or retain OCR text.
/// </summary>
public sealed class WechatOcrPreviewService
{
    private const int Srccopy = 0x00CC0020;

    public string LastDiagnostic { get; private set; } = "Preview disabled";

    public async Task<WechatOcrPreview?> TryCapturePreviewAsync()
    {
        try
        {
            using var bitmap = await Task.Run(CaptureVisibleConversationList);
            if (bitmap is null)
            {
                LastDiagnostic = "WeChat window is minimized, hidden, or too small for local preview";
                return null;
            }

            var text = await RecognizeAsync(bitmap);
            if (string.IsNullOrWhiteSpace(text))
            {
                LastDiagnostic = "OCR did not find readable text in the visible WeChat conversation list";
                return null;
            }

            var preview = ParsePreview(text);
            if (preview is null)
            {
                LastDiagnostic = "OCR text did not contain a usable conversation preview";
                return null;
            }

            LastDiagnostic = "Visible WeChat conversation list recognized locally";
            return preview;
        }
        catch (Exception exception) when (exception is ExternalException or COMException or UnauthorizedAccessException)
        {
            LastDiagnostic = "Visible window capture was unavailable";
            return null;
        }
        catch (Exception)
        {
            LastDiagnostic = "Local OCR preview failed; unread reminder remains active";
            return null;
        }
    }

    private static Bitmap? CaptureVisibleConversationList()
    {
        var process = Process.GetProcessesByName("Weixin")
            .FirstOrDefault(candidate => candidate.MainWindowHandle != IntPtr.Zero && IsWindowVisible(candidate.MainWindowHandle) && !IsIconic(candidate.MainWindowHandle));
        if (process is null || !GetWindowRect(process.MainWindowHandle, out var bounds))
        {
            return null;
        }

        var windowWidth = bounds.Right - bounds.Left;
        var windowHeight = bounds.Bottom - bounds.Top;
        if (windowWidth < 360 || windowHeight < 300)
        {
            return null;
        }

        // Weixin's left navigation strip is usually about 60-80 physical pixels.
        // Crop only the conversation list; never capture the active chat body or the whole desktop.
        var cropLeft = bounds.Left + Math.Min(82, Math.Max(58, windowWidth / 8));
        var cropTop = bounds.Top + Math.Min(96, Math.Max(70, windowHeight / 8));
        var cropWidth = Math.Min(410, Math.Max(230, (int)(windowWidth * 0.40))) - (cropLeft - bounds.Left - 58);
        var cropHeight = Math.Max(120, windowHeight - (cropTop - bounds.Top) - 42);
        if (cropWidth < 180 || cropHeight < 120)
        {
            return null;
        }

        var bitmap = new Bitmap(cropWidth, cropHeight, PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(bitmap);
        var destination = graphics.GetHdc();
        var source = GetDC(IntPtr.Zero);
        try
        {
            if (!BitBlt(destination, 0, 0, cropWidth, cropHeight, source, cropLeft, cropTop, Srccopy))
            {
                bitmap.Dispose();
                return null;
            }
        }
        finally
        {
            graphics.ReleaseHdc(destination);
            ReleaseDC(IntPtr.Zero, source);
        }

        return bitmap;
    }

    private static async Task<string> RecognizeAsync(Bitmap bitmap)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine is null)
        {
            return string.Empty;
        }

        using var stream = new InMemoryRandomAccessStream();
        using var bytes = new MemoryStream();
        bitmap.Save(bytes, ImageFormat.Png);
        var writer = new DataWriter(stream);
        writer.WriteBytes(bytes.ToArray());
        await writer.StoreAsync();
        writer.DetachStream();
        stream.Seek(0);

        var decoder = await BitmapDecoder.CreateAsync(stream);
        using var softwareBitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(softwareBitmap);
        return result.Text;
    }

    private static WechatOcrPreview? ParsePreview(string ocrText)
    {
        var lines = ocrText
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Length is > 0 and <= 80)
            .Where(line => !IsMetadata(line))
            .Take(12)
            .ToList();
        if (lines.Count < 2)
        {
            return null;
        }

        var title = lines[0];
        var body = string.Join(' ', lines.Skip(1).Take(2));
        if (body.Length > 110)
        {
            body = body[..110];
        }

        return new WechatOcrPreview(title, body, DateTimeOffset.Now);
    }

    private static bool IsMetadata(string text)
    {
        var compact = text.Replace(" ", string.Empty);
        return compact.Contains("搜索", StringComparison.OrdinalIgnoreCase) ||
               compact.Contains("通讯录", StringComparison.OrdinalIgnoreCase) ||
               compact.Contains("聊天", StringComparison.OrdinalIgnoreCase) ||
               compact is "更多" or "设置" ||
               System.Text.RegularExpressions.Regex.IsMatch(compact, "^(\\d{1,2}:\\d{2}|昨天|星期[一二三四五六日天]|\\d+)$");
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight, IntPtr hdcSrc, int nXSrc, int nYSrc, int dwRop);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
