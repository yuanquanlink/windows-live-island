$ErrorActionPreference = 'Stop'

$expectedThumbprint = 'F23465355333898F91714B87DDFBABDADEC42D53'
$certificatePath = (Join-Path $PSScriptRoot 'artifacts\certificate\LiveIsland.Probe.cer')
$packagePath = (Join-Path $PSScriptRoot 'artifacts\LiveIsland.Probe_0.2.0.0_x64.msix')
$resultPath = (Join-Path $PSScriptRoot 'artifacts\elevated-install-result.json')

try {
    $imported = Import-Certificate -FilePath $certificatePath -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople'
    if ($imported.Thumbprint -ne $expectedThumbprint) {
        throw "Unexpected certificate thumbprint: $($imported.Thumbprint)"
    }

    Add-AppxPackage -Path $packagePath -ForceApplicationShutdown
    $package = Get-AppxPackage -Name 'TheOne.LiveIslandProbe'
    if (-not $package) {
        throw 'Package registration could not be verified.'
    }

    [pscustomobject]@{
        Success = $true
        CertificateThumbprint = $imported.Thumbprint
        CertificateStore = 'LocalMachine\TrustedPeople'
        PackageFullName = $package.PackageFullName
        PackageFamilyName = $package.PackageFamilyName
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
