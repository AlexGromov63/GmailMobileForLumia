[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[A-Fa-f0-9 ]+$')]
    [string]$CertificateThumbprint,
    [string]$MSBuildPath = 'msbuild.exe'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$project = Join-Path $PSScriptRoot '..\src\UwpApp\GmailMobile.csproj'
$manifestPath = Join-Path $PSScriptRoot '..\src\UwpApp\Package.appxmanifest'
[xml]$manifest = Get-Content -LiteralPath $manifestPath -Raw
$publisher = $manifest.Package.Identity.Publisher
if ($publisher -eq 'CN=MyPublisher' -or $manifest.Package.Properties.PublisherDisplayName -eq 'My Publisher') {
    throw 'Set the release Publisher and PublisherDisplayName in Package.appxmanifest before packaging.'
}

$thumbprint = $CertificateThumbprint.Replace(' ', '')
$certificate = Get-Item -LiteralPath "Cert:\CurrentUser\My\$thumbprint"
if (!$certificate.HasPrivateKey) { throw 'The signing certificate must have a private key.' }
if ($certificate.Subject -cne $publisher) { throw 'The certificate subject must exactly match the manifest Publisher.' }
if ($certificate.NotBefore -gt (Get-Date) -or $certificate.NotAfter -le (Get-Date)) {
    throw 'The signing certificate is not currently valid.'
}
$msbuild = Get-Command $MSBuildPath -ErrorAction Stop
$properties = @(
    '/p:Configuration=Release',
    '/p:Platform=ARM',
    '/p:AppxBundle=Always',
    '/p:AppxBundlePlatforms=ARM',
    '/p:UapAppxPackageBuildMode=SideloadOnly',
    '/p:AppxPackageSigningEnabled=true',
    "/p:PackageCertificateThumbprint=$thumbprint"
)
# Separate restore/build invocations also work with the VS 2017 MSBuild toolset.
& $msbuild.Source $project '/t:Restore' @properties
if ($LASTEXITCODE -ne 0) { throw "Package restore failed (exit $LASTEXITCODE)." }
& $msbuild.Source $project '/t:Rebuild' '/p:GenerateAppxPackageOnBuild=true' @properties
if ($LASTEXITCODE -ne 0) { throw "Release packaging failed (exit $LASTEXITCODE)." }
Write-Host 'Release ARM packaging completed. See src\UwpApp\AppPackages and complete the Lumia release checklist.'
