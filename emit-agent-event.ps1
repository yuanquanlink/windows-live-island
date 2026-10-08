param(
    [Parameter(Mandatory = $true)] [string]$Agent,
    [Parameter(Mandatory = $true)] [ValidateSet('Running','Attention','Question','Complete','Error')] [string]$State,
    [string]$Summary = '',
    [string]$ReturnCommand = ''
)

$package = Get-AppxPackage -Name 'TheOne.LiveIslandProbe' | Select-Object -First 1
$directory = if ($package) {
    Join-Path $env:LOCALAPPDATA "Packages\$($package.PackageFamilyName)\LocalCache\Local\LiveIslandProbe"
} else {
    Join-Path $env:LOCALAPPDATA 'LiveIslandProbe'
}
$path = Join-Path $directory 'agent-events.jsonl'
New-Item -ItemType Directory -Path $directory -Force | Out-Null
$event = [ordered]@{
    agent = $Agent
    state = $State
    summary = $Summary
    returnCommand = $ReturnCommand
    updatedAt = [DateTimeOffset]::Now.ToString('O')
}
[Text.Encoding]::UTF8.GetBytes(($event | ConvertTo-Json -Compress) + [Environment]::NewLine) | Add-Content -LiteralPath $path -Encoding Byte
Write-Output "Agent event written: $Agent / $State"
