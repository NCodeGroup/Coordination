# Copyright (c) 2026 Marcin Polewski
# SPDX-License-Identifier: MIT

<#
.SYNOPSIS
    Checks that the build fails a project that compiles against a Microsoft.Extensions package of a major other than its
    target framework's (ADR-1066), and passes one on the band.

.DESCRIPTION
    Builds the fixture projects under tests/BandFixtures, which are in no solution: Direct references
    Microsoft.Extensions.Primitives 11.0.1 on net10.0, Transitive references a package built here, Band.Carrier, that
    depends on it, and OnBand references 10.0.16. The first two must fail with NCC1066 naming Primitives 11.0.1, and
    the last must build. Needs nuget.org, as every restore does. CI runs it in a step of .github/workflows/ci.yml.

.EXAMPLE
    ./build/Test-BandCheck.ps1
#>
#Requires -Version 7.6
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$feed = Join-Path $root 'artifacts/band-feed'
Remove-Item -LiteralPath $feed -Recurse -Force -ErrorAction Ignore
New-Item -ItemType Directory -Force -Path $feed | Out-Null

# A package with no assemblies, only a dependency on the off-band package.
$nuspec = @'
<?xml version="1.0" encoding="utf-8"?>
<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
  <metadata>
    <id>Band.Carrier</id>
    <version>1.0.0</version>
    <authors>fixture</authors>
    <description>Fixture of build/Test-BandCheck.ps1.</description>
    <dependencies>
      <group targetFramework="net10.0">
        <dependency id="Microsoft.Extensions.Primitives" version="11.0.1" />
      </group>
    </dependencies>
  </metadata>
</package>
'@
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open((Join-Path $feed 'Band.Carrier.1.0.0.nupkg'), 'Create')
try {
    foreach ($entry in @(@('Band.Carrier.nuspec', $nuspec), @('lib/net10.0/_._', ''))) {
        $stream = $archive.CreateEntry($entry[0]).Open()
        $writer = [IO.StreamWriter]::new($stream)
        $writer.Write($entry[1])
        $writer.Dispose()
    }
}
finally { $archive.Dispose() }

$sources = "https://api.nuget.org/v3/index.json;$feed"
$failed = $false
foreach ($case in @(
        @{ Name = 'Direct'; Version = '11.0.1'; Fails = $true },
        @{ Name = 'Transitive'; Version = '11.0.1'; Fails = $true },
        @{ Name = 'OnBand'; Version = '10.0.16'; Fails = $false })) {
    $project = Join-Path $root "tests/BandFixtures/$($case.Name)/$($case.Name).csproj"
    $output = dotnet build $project --nologo "-p:BandPackageVersion=$($case.Version)" "-p:RestoreSources=$sources" -p:NuGetAudit=false 2>&1 | Out-String
    $exit = $LASTEXITCODE
    $ok = if ($case.Fails) { $exit -ne 0 -and $output.Contains('error NCC1066') -and $output.Contains("Microsoft.Extensions.Primitives $($case.Version)") } else { $exit -eq 0 }
    "$($ok ? 'PASSED' : 'FAILED'): $($case.Name) $($case.Fails ? 'fails the band check' : 'builds')"
    if (-not $ok) { $output; $failed = $true }
}
Remove-Item -LiteralPath $feed -Recurse -Force -ErrorAction Ignore
if ($failed) { exit 1 }
