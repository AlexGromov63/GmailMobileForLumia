#requires -Version 5.1
[CmdletBinding()]
param(
    # Omit for first-time sideload setup; pass a thumbprint to pin later builds.
    [ValidatePattern('^[A-Fa-f0-9 ]{40,}$')]
    [string]$CertificateThumbprint,
    [string]$MSBuildPath = 'msbuild.exe',
    # Hosted runners have newer SDKs. Local VS 2017 builds keep the project default.
    [ValidatePattern('^10\.0\.[0-9]+\.0$')]
    [string]$TargetPlatformVersion
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$project = Join-Path $PSScriptRoot '..\src\UwpApp\GmailMobile.csproj'
$manifestPath = Join-Path $PSScriptRoot '..\src\UwpApp\Package.appxmanifest'
[xml]$manifest = Get-Content -LiteralPath $manifestPath -Raw
$publisher = [string]$manifest.Package.Identity.Publisher
$publisherName = [string]$manifest.Package.Properties.PublisherDisplayName
if ([string]::IsNullOrWhiteSpace($publisher) -or $publisher -eq 'CN=MyPublisher' -or
    [string]::IsNullOrWhiteSpace($publisherName) -or $publisherName -eq 'My Publisher') {
    throw 'Set the Publisher and PublisherDisplayName in Package.appxmanifest before packaging.'
}

# Resolve build tools before creating a certificate or writing output.
$msbuild = Get-Command $MSBuildPath -CommandType Application -ErrorAction SilentlyContinue
if (-not $msbuild) {
    throw 'MSBuild was not found. Run from a VS 2017 Developer Command Prompt, or pass -MSBuildPath with the path to MSBuild.exe.'
}
$store = 'Cert:\CurrentUser\My'
if (-not (Test-Path -LiteralPath $store)) {
    throw 'Run this script in Windows PowerShell on your Windows build machine.'
}

function Get-SigningCertificateProblem($candidate) {
    if ($candidate.Subject -cne $publisher) { return 'The full subject does not exactly match the manifest Publisher.' }
    if (-not $candidate.HasPrivateKey) { return 'The certificate has no private key.' }
    $now = Get-Date
    if ($candidate.NotBefore -gt $now -or $candidate.NotAfter -le $now) { return 'The certificate is not currently valid.' }
    foreach ($extension in $candidate.Extensions) {
        if ($extension.Oid.Value -eq '2.5.29.37') {
            $eku = New-Object System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension
            $eku.CopyFrom($extension)
            if (-not ($eku.EnhancedKeyUsages | Where-Object { $_.Value -eq '1.3.6.1.5.5.7.3.3' })) {
                return 'The certificate EKU does not allow code signing.'
            }
        }
        elseif ($extension.Oid.Value -eq '2.5.29.15') {
            $usage = New-Object System.Security.Cryptography.X509Certificates.X509KeyUsageExtension
            $usage.CopyFrom($extension)
            if ($usage.KeyUsages -ne [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature) {
                return 'The certificate Key Usage must be Digital Signature when present.'
            }
        }
        elseif ($extension.Oid.Value -eq '2.5.29.19') {
            $constraints = New-Object System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension
            $constraints.CopyFrom($extension)
            if ($constraints.CertificateAuthority) { return 'Use an end-entity signing certificate, not a CA certificate.' }
        }
    }
    return $null
}

$certificate = $null
if ($CertificateThumbprint) {
    $thumbprint = $CertificateThumbprint.Replace(' ', '')
    if ($thumbprint -notmatch '^[A-Fa-f0-9]{40}$') { throw 'A certificate thumbprint must contain 40 hexadecimal characters.' }
    $certificate = Get-Item -LiteralPath "$store\$thumbprint" -ErrorAction Stop
}
else {
    # Match the entire publisher DN, not just its CN, and filter unusable
    # certificates before choosing one. An expired certificate may sort first.
    $matching = @(Get-ChildItem -LiteralPath $store | Where-Object { $_.Subject -ceq $publisher })
    $certificate = $matching |
        Where-Object { -not (Get-SigningCertificateProblem $_) } |
        Sort-Object -Property @{ Expression = 'NotAfter'; Descending = $true }, Thumbprint |
        Select-Object -First 1
    if (-not $certificate) {
        if ($matching.Count -gt 0) {
            throw 'Certificates for this publisher exist, but none is usable. Create or import a valid signing certificate and pass its -CertificateThumbprint. Existing keys were left unchanged.'
        }
        Write-Host "Creating a self-signed sideload certificate for '$publisher'."
        # App-package signing profile: RSA/SHA256, code signing, non-CA.
        $settings = @{
            Subject = $publisher
            Type = 'Custom'
            CertStoreLocation = $store
            FriendlyName = "$publisherName sideload signing"
            KeyAlgorithm = 'RSA'
            KeyLength = 2048
            HashAlgorithm = 'SHA256'
            KeyExportPolicy = 'Exportable'
            KeyUsage = 'DigitalSignature'
            NotAfter = (Get-Date).AddYears(1)
            TextExtension = @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
        }
        $certificate = New-SelfSignedCertificate @settings
    }
}
$problem = Get-SigningCertificateProblem $certificate
if ($problem) { throw "Signing certificate $($certificate.Thumbprint): $problem" }
Write-Host "Signing as '$publisherName': $($certificate.Thumbprint), valid until $($certificate.NotAfter)."

$output = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\src\UwpApp\AppPackages'))
New-Item -ItemType Directory -Path $output -Force | Out-Null
$publicCertificate = Join-Path $output ("GmailMobile-" + $certificate.Thumbprint + '.cer')
# Export only the public certificate for device trust. The private key stays
# in CurrentUser\My; no PFX or passwords are written by the script.
Export-Certificate -Cert $certificate -FilePath $publicCertificate -Force | Out-Null
$properties = @(
    '/p:Configuration=Release',
    '/p:Platform=ARM',
    '/p:AppxBundle=Always',
    '/p:AppxBundlePlatforms=ARM',
    '/p:UapAppxPackageBuildMode=SideloadOnly',
    '/p:AppxPackageSigningEnabled=true',
    '/p:AppxAutoIncrementPackageRevision=false',
    '/p:PackageCertificateKeyFile=',
    "/p:PackageCertificateThumbprint=$($certificate.Thumbprint)"
)
if ($TargetPlatformVersion) {
    $properties += "/p:TargetPlatformVersion=$TargetPlatformVersion"
}
# Separate restore/build invocations also work with the VS 2017 MSBuild toolset.
& $msbuild.Source $project '/t:Restore' @properties
if ($LASTEXITCODE -ne 0) { throw "Package restore failed (exit $LASTEXITCODE)." }
& $msbuild.Source $project '/t:Rebuild' '/p:GenerateAppxPackageOnBuild=true' @properties
if ($LASTEXITCODE -ne 0) { throw "Release packaging failed (exit $LASTEXITCODE)." }
Write-Host "Release ARM package output: $output"
Write-Host "Public certificate for device trust: $publicCertificate"
Write-Host 'Keep a password-protected backup of the signing private key for future builds. Do not distribute the private key.'
