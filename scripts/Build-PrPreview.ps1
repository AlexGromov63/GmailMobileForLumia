#requires -Version 5.1
# Run on an isolated, disposable GitHub-hosted Windows runner only.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($env:GITHUB_EVENT_NAME -ne 'pull_request' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'This script is for GitHub-hosted PR jobs. Use Build-Release.ps1 for local builds.'
}

# Work on a private copy. Never edit the release manifest in the checkout.
$work = Join-Path $env:RUNNER_TEMP 'lumia-build'
$output = Join-Path $env:RUNNER_TEMP 'lumia-preview'
New-Item -ItemType Directory -Path "$work\scripts", "$work\src", $output | Out-Null
Copy-Item -LiteralPath "$PSScriptRoot\Build-Release.ps1" -Destination "$work\scripts"
Copy-Item -LiteralPath "$PSScriptRoot\..\src\UwpApp" -Destination "$work\src" -Recurse
$project = Join-Path $work 'src\UwpApp'
$packages = Join-Path $project 'AppPackages'
if (Test-Path -LiteralPath $packages) { throw 'Expected a clean build directory.' }

# A preview has its own app storage, tile and certificate. Keep the source version
# and minimum OS intact. A production update must never target this package.
$path = Join-Path $project 'Package.appxmanifest'
$manifest = New-Object System.Xml.XmlDocument
$manifest.Load($path)
$name = 'GmailMobile.Preview'
$publisher = 'CN=GmailMobile Lumia Preview'
$label = 'Gmail Mobile Preview'
$identity = $manifest.Package.Identity
$identity.SetAttribute('Name', $name)
$identity.SetAttribute('Publisher', $publisher)
$manifest.Package.PhoneIdentity.SetAttribute('PhoneProductId', 'b3c1f47c-eda8-4be0-8973-6b55ce4a721f')
$manifest.Package.Properties.DisplayName = $label
$manifest.Package.Properties.PublisherDisplayName = $label
$manifest.Package.Applications.Application.VisualElements.SetAttribute('DisplayName', $label)
$manifest.Save($path)

# The runner has an empty personal store for this publisher. Build-Release
# generates a disposable test certificate and exports only its public part.
& "$work\scripts\Build-Release.ps1" -TargetPlatformVersion '10.0.19041.0'

$bundles = @(Get-ChildItem -LiteralPath $packages -File -Recurse -Filter '*.appxbundle')
$certs = @(Get-ChildItem -LiteralPath $packages -File -Filter 'GmailMobile-*.cer')
if ($bundles.Count -ne 1 -or $certs.Count -ne 1) {
    throw 'Expected one ARM bundle and one public preview certificate.'
}
$bundle = $bundles[0]
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::OpenRead($bundle.FullName)
try {
    if (-not $archive.GetEntry('AppxSignature.p7x')) { throw 'Missing package signature.' }
    $stream = $archive.GetEntry('AppxMetadata/AppxBundleManifest.xml').Open()
    try {
        $metadata = New-Object System.Xml.XmlDocument
        $metadata.Load($stream)
    } finally { $stream.Dispose() }
    $apps = @($metadata.Bundle.Packages.Package | Where-Object { $_.GetAttribute('Type') -eq 'application' })
    if ($metadata.Bundle.Identity.GetAttribute('Name') -cne $name -or
        $metadata.Bundle.Identity.Publisher -cne $publisher -or
        $apps.Count -ne 1 -or $apps[0].Architecture -ne 'arm' -or
        $apps[0].Version -ne $identity.Version) {
        throw 'The bundle does not match the expected preview identity, ARM architecture or source version.'
    }
} finally { $archive.Dispose() }

# Only stage the installable files. Keep the test package out of the release
# updater's filename pattern even if someone copies it to a GitHub release.
Copy-Item -LiteralPath $bundle.FullName -Destination "$output\GmailMobilePreview_$($identity.Version)_arm.appxbundle"
Copy-Item -LiteralPath $certs[0].FullName -Destination "$output\GmailMobilePreview.cer"
$dependencies = Join-Path $bundle.DirectoryName 'Dependencies'
if (Test-Path -LiteralPath $dependencies) {
    Get-ChildItem -LiteralPath $dependencies -Recurse -File -Filter '*.appx' | ForEach-Object {
        $relative = $_.FullName.Substring($dependencies.Length + 1)
        $dest = Join-Path "$output\Dependencies" $relative
        New-Item -ItemType Directory -Path (Split-Path -Parent $dest) -Force | Out-Null
        Copy-Item -LiteralPath $_.FullName -Destination $dest
    }
}
Write-Host "Staged $label $($identity.Version) for ARM."
