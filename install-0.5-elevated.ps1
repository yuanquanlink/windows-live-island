$ErrorActionPreference = 'Stop'

$certificatePath = (Join-Path $PSScriptRoot 'artifacts\certificate\LiveIsland.Probe_0.5.cer')
$packagePath = (Join-Path $PSScriptRoot 'artifacts\LiveIsland.Probe_0.5.0.0_x64.msix')
$resultPath = (Join-Path $PSScriptRoot 'artifacts\install-0.5-result.json')

try {
    $imported = Import-Certificate -FilePath $certificatePath -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople'
    Add-AppxPackage -Path $packagePath -ForceApplicationShutdown
    $package = Get-AppxPackage -Name 'TheOne.LiveIslandProbe'
    if (-not $package -or $package.Version -ne [version]'0.5.0.0') {
        throw 'Package registration could not be verified at version 0.5.0.0.'
    }

    [pscustomobject]@{
        Success = $true
        CertificateThumbprint = $imported.Thumbprint
        CertificateStore = 'LocalMachine\\TrustedPeople'
        PackageFullName = $package.PackageFullName
        PackageStatus = [string]$package.Status
        RecordedAt = [DateTimeOffset]::Now.ToString('O')
    } | ConvertTo-Json | Set-Content -LiteralPath $resultPath -Encoding UTF8
}
catch {
    [pscustomobject]@{
        Success = $false
        ErrorType = $_.Exception.GetType().FullName
        ErrorMessage = $_.Exception.Message
        HResult = ('0x{0:X8}' -f $_.Exception.HResult)
        RecordedAt = [DateTimeOffset]::Now.ToString('O')
    } | ConvertTo-Json | Set-Content -LiteralPath $resultPath -Encoding UTF8
    exit 1
}
