param(
    [Parameter(Mandatory = $true)]
    [int]$ParentProcessId
)

$ErrorActionPreference = 'Stop'
$wechatAutomationId = 'Appid: {6D809377-6AF0-444B-8957-A3773F02200E}\Tencent\Weixin\Weixin.exe'
$redSampleThreshold = 8
$signalCooldownMilliseconds = 4000

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class LiveIslandTaskbarPixels {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindow(string className, string windowName);
    [DllImport("user32.dll")]
    public static extern IntPtr GetDC(IntPtr windowHandle);
    [DllImport("user32.dll")]
    public static extern int ReleaseDC(IntPtr windowHandle, IntPtr deviceContext);
    [DllImport("gdi32.dll")]
    public static extern uint GetPixel(IntPtr deviceContext, int x, int y);
}
'@

function Write-ProtocolLine([string]$line) {
    [Console]::Out.WriteLine($line)
    [Console]::Out.Flush()
}

function Find-WechatTaskbarButton {
    $taskbarHandle = [LiveIslandTaskbarPixels]::FindWindow('Shell_TrayWnd', $null)
    if ($taskbarHandle -eq [IntPtr]::Zero) {
        return $null
    }

    $taskbar = [System.Windows.Automation.AutomationElement]::FromHandle($taskbarHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty,
        $wechatAutomationId)
    return $taskbar.FindFirst(
        [System.Windows.Automation.TreeScope]::Descendants,
        $condition)
}

function Get-RedMask($button) {
    $rectangle = $button.Current.BoundingRectangle
    if ($rectangle.IsEmpty -or $rectangle.Width -lt 1 -or $rectangle.Height -lt 1) {
        return $null
    }

    $left = [Math]::Floor($rectangle.Left)
    $top = [Math]::Floor($rectangle.Top)
    $right = [Math]::Ceiling($rectangle.Right)
    $bottom = [Math]::Ceiling($rectangle.Bottom)
    $widthSamples = [Math]::Max(0, [int](($right - $left + 1) / 2))
    $heightSamples = [Math]::Max(0, [int](($bottom - $top + 1) / 2))
    $mask = New-Object 'bool[]' ($widthSamples * $heightSamples)
    $redSampleCount = 0
    $index = 0
    $desktopDc = [LiveIslandTaskbarPixels]::GetDC([IntPtr]::Zero)
    if ($desktopDc -eq [IntPtr]::Zero) {
        return $null
    }

    try {
        for ($y = $top; $y -lt $bottom; $y += 2) {
            for ($x = $left; $x -lt $right; $x += 2) {
                $color = [LiveIslandTaskbarPixels]::GetPixel($desktopDc, $x, $y)
                $red = $color -band 255
                $green = ($color -shr 8) -band 255
                $blue = ($color -shr 16) -band 255
                $isRed = $color -ne [uint32]::MaxValue -and
                    $red -ge 170 -and $red -gt ($green + 45) -and $red -gt ($blue + 45)
                if ($index -lt $mask.Length) {
                    $mask[$index] = $isRed
                    $index++
                }
                if ($isRed) {
                    $redSampleCount++
                }
            }
        }
    }
    finally {
        [LiveIslandTaskbarPixels]::ReleaseDC([IntPtr]::Zero, $desktopDc) | Out-Null
    }

    return [pscustomobject]@{ Mask = $mask; RedSampleCount = $redSampleCount }
}

function Get-MaskDifference([bool[]]$first, [bool[]]$second) {
    if ($first.Length -ne $second.Length) {
        return [int]::MaxValue
    }

    $differences = 0
    for ($index = 0; $index -lt $first.Length; $index++) {
        if ($first[$index] -ne $second[$index]) {
            $differences++
        }
    }
    return $differences
}

$button = $null
$lastMask = $null
$lastRedSampleCount = 0
$lastSignalAt = [DateTimeOffset]::MinValue
$lastStatus = ''

while (Get-Process -Id $ParentProcessId -ErrorAction SilentlyContinue) {
    try {
        if ($null -eq $button) {
            $button = Find-WechatTaskbarButton
        }

        if ($null -eq $button) {
            if ($lastStatus -ne 'WaitingForWeChat') {
                Write-ProtocolLine 'STATUS|WaitingForWeChat'
                $lastStatus = 'WaitingForWeChat'
            }
            Start-Sleep -Milliseconds 1000
            continue
        }

        $sample = Get-RedMask $button
        if ($null -eq $sample) {
            $button = $null
            Start-Sleep -Milliseconds 500
            continue
        }

        if ($lastStatus -ne 'Active') {
            Write-ProtocolLine ("STATUS|Active|{0}" -f $sample.RedSampleCount)
            $lastStatus = 'Active'
        }

        $isUnread = $sample.RedSampleCount -ge $redSampleThreshold
        if ($null -eq $lastMask) {
            if ($isUnread) {
                $now = [DateTimeOffset]::Now
                Write-ProtocolLine ("UNREAD|{0}|{1}" -f $now.ToUnixTimeMilliseconds(), $sample.RedSampleCount)
                $lastSignalAt = $now
            }
        }
        else {
            $wasUnread = $lastRedSampleCount -ge $redSampleThreshold
            $changedRedSamples = Get-MaskDifference $lastMask $sample.Mask
            $now = [DateTimeOffset]::Now
            $enoughTimePassed = ($now - $lastSignalAt).TotalMilliseconds -ge $signalCooldownMilliseconds
            $badgeChanged = $wasUnread -and $isUnread -and
                $lastRedSampleCount -lt 100 -and $sample.RedSampleCount -lt 100 -and
                $changedRedSamples -ge 4
            $attentionFlashStarted = $isUnread -and
                $sample.RedSampleCount -ge ($lastRedSampleCount + 6)

            if ($enoughTimePassed -and ((-not $wasUnread -and $isUnread) -or
                $badgeChanged -or $attentionFlashStarted)) {
                Write-ProtocolLine ("UNREAD|{0}|{1}" -f $now.ToUnixTimeMilliseconds(), $sample.RedSampleCount)
                $lastSignalAt = $now
            }
        }

        $lastMask = $sample.Mask
        $lastRedSampleCount = $sample.RedSampleCount
    }
    catch {
        $button = $null
        if ($lastStatus -ne 'Retrying') {
            Write-ProtocolLine 'STATUS|Retrying'
            $lastStatus = 'Retrying'
        }
    }

    Start-Sleep -Milliseconds 500
}
