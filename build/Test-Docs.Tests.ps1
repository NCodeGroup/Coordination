<#
.SYNOPSIS
    Tests build/Test-Docs.ps1 against Markdown fixtures.

.DESCRIPTION
    Writes each fixture page under a new folder in the system temp folder, runs the checker on it in a child
    PowerShell, and compares the exit code and the output lines with what the case expects. It writes PASS or FAIL per
    case and a total, and exits 1 when any case failed.

.EXAMPLE
    ./build/Test-Docs.Tests.ps1
#>
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$b = [string][char]96
$checker = Join-Path $PSScriptRoot 'Test-Docs.ps1'
$pwsh = (Get-Process -Id $PID).Path
$root = Join-Path ([IO.Path]::GetTempPath()) ('test-docs-' + [guid]::NewGuid().ToString('n'))
$passed = 0
$failed = 0

# Runs the checker on a fixture and prints PASS or FAIL for the case.
function Test-Case(
    [string]$Name,
    [hashtable]$Files,
    [string[]]$Arguments = @(),
    [int]$ExitCode,
    [string[]]$Expected = @(),
    [string[]]$Unexpected = @(),
    [string]$Page = 'page.md'
) {
    $dir = Join-Path $root ([guid]::NewGuid().ToString('n'))
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    foreach ($file in $Files.Keys) {
        Set-Content -LiteralPath (Join-Path $dir $file) -Value $Files[$file]
    }

    $output = @(& $pwsh -NoProfile -File $checker -Path (Join-Path $dir $Page) @Arguments)
    $code = $LASTEXITCODE

    $reasons = [System.Collections.Generic.List[string]]::new()
    if ($code -ne $ExitCode) {
        $reasons.Add("exit code $code, expected $ExitCode")
    }
    foreach ($e in $Expected) {
        if (-not (@($output | Where-Object { "$_".EndsWith($e, [StringComparison]::Ordinal) }).Count)) {
            $reasons.Add("no output line ends with '$e'")
        }
    }
    foreach ($u in $Unexpected) {
        if (@($output | Where-Object { "$_".Contains($u) }).Count) {
            $reasons.Add("an output line contains '$u'")
        }
    }

    if ($reasons.Count) {
        $script:failed++
        Write-Output "FAIL: ${Name}: $($reasons -join '; ')"
        Write-Output ($output | ForEach-Object { "    $_" })
    }
    else {
        $script:passed++
        Write-Output "PASS: $Name"
    }
}

try {
    Test-Case -Name 'clean page' -ExitCode 0 -Expected @('Docs OK: 1 file(s).') -Files @{
        'page.md'  = @(
            '# Clean'
            "See [other](other.md), [its part](other.md#part-one), [here](#clean), [the site](https://example.com/missing) and ${b}[code](missing.md)${b}."
        )
        'other.md' = @('# Other', '## Part One')
    }

    Test-Case -Name 'broken link' -ExitCode 1 -Expected @('page.md:3: missing.md (no such file)') -Files @{
        'page.md' = @('# Broken', '', 'See [gone](missing.md).')
    }

    Test-Case -Name 'broken anchor' -ExitCode 1 -Expected @('page.md:2: other.md#part-two (no such heading)') -Files @{
        'page.md'  = @('# Anchor', 'See [part](other.md#part-two).')
        'other.md' = @('# Other', '## Part One')
    }

    Test-Case -Name 'duplicate heading' -ExitCode 1 `
        -Expected @('page.md:8: #setup-3 (no such heading)') `
        -Unexpected @('#setup (', '#setup-1 (', '#setup-2 (') -Files @{
        'page.md' = @(
            '# Title'
            '## Setup'
            '## Setup'
            '## Setup'
            '[a](#setup)'
            '[b](#setup-1)'
            '[c](#setup-2)'
            '[d](#setup-3)'
        )
    }

    Test-Case -Name 'missing heading' -ExitCode 1 -Arguments @('-Heading', '## Absent') `
        -Expected @("page.md: missing heading '## Absent'") -Files @{
        'page.md' = @('# Page', '## Present')
    }

    Test-Case -Name 'missing text' -ExitCode 1 -Arguments @('-Contains', 'absent text') `
        -Expected @("page.md: missing text 'absent text'") -Files @{
        'page.md' = @('# Page')
    }

    Test-Case -Name 'file not found' -ExitCode 1 -Page 'absent.md' -Expected @('absent.md: file not found') -Files @{}
}
finally {
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Output "Tests: $passed passed, $failed failed."
if ($failed) { exit 1 }
exit 0
