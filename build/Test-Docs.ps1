<#
.SYNOPSIS
    Checks Markdown pages: that their relative links and heading anchors resolve, and optionally that they have
    given headings and text.

.DESCRIPTION
    For each page it reads the lines outside fenced code, finds each inline link outside code spans, skips the ones with
    a scheme such as http, https or mailto, and requires the linked file to exist and, when the link has an anchor and
    the target is a Markdown file, a heading of that file to have that anchor under GitHub's rules. It also requires
    each -Heading to equal a whole line of every page and each -Contains to occur in every page. It follows CommonMark
    for fences: a fence closes only on a line of its own character, at least as long as the opening run, and an
    unclosed fence runs to the end of the file. It writes each problem and exits 1 when there was any, otherwise it
    writes the number of pages checked and exits 0.

.PARAMETER Path
    The Markdown files to check, relative to the current folder or absolute.

.PARAMETER Heading
    Heading lines, such as '## Components', that each page must contain as a whole line.

.PARAMETER Contains
    Text that each page must contain.

.EXAMPLE
    ./build/Test-Docs.ps1 -Path docs/architecture.md
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string[]]$Path,
    [string[]]$Heading = @(),
    [string[]]$Contains = @()
)
$ErrorActionPreference = 'Stop'
$b = [string][char]96
$fenceOpenPattern = "^\s*(?<run>${b}{3,}(?=[^${b}]*$)|~{3,})"
$problems = [System.Collections.Generic.List[string]]::new()

# Returns the lines outside fenced code as objects with the 1-based Number and the Text of each line. It follows
# CommonMark: a fence closes only on a line of its own character, at least as long as the opening run, and an unclosed
# fence runs to the end of the file.
function Get-OutsideFence([string]$File) {
    $fence = $null
    $number = 0
    foreach ($line in (Get-Content -LiteralPath $File)) {
        $number++
        if ($fence) {
            $trimmed = $line.Trim()
            if ($trimmed.Length -ge $fence.Length -and $trimmed -ceq ([string]$fence[0]) * $trimmed.Length) { $fence = $null }
            continue
        }
        if ($line -match $fenceOpenPattern) { $fence = $Matches['run']; continue }
        [pscustomobject]@{ Number = $number; Text = $line }
    }
}

# Returns the GitHub anchors of the headings of a Markdown file, a repeated one with the suffix -1, -2, and so on.
function Get-Anchors([string]$File) {
    $seen = @{}
    foreach ($entry in (Get-OutsideFence $File)) {
        if ($entry.Text -notmatch '^#{1,6}\s+(.+?)\s*#*\s*$') { continue }
        $slug = $Matches[1].ToLowerInvariant() -replace '[^\p{L}\p{N}\s_-]', '' -replace ' ', '-'
        if ($seen.ContainsKey($slug)) {
            $seen[$slug]++
            "$slug-$($seen[$slug])"
        }
        else {
            $seen[$slug] = 0
            $slug
        }
    }
}

$anchorCache = @{}
$count = 0
foreach ($p in $Path) {
    $count++
    $abs = if ([IO.Path]::IsPathRooted($p)) { $p } else { Join-Path (Get-Location) $p }
    if (-not (Test-Path -LiteralPath $abs -PathType Leaf)) {
        $problems.Add("${p}: file not found")
        continue
    }
    $raw = Get-Content -LiteralPath $abs -Raw
    if (-not $raw) { $raw = '' }
    $lines = @(Get-OutsideFence $abs)

    foreach ($h in $Heading) {
        if (-not ($lines | Where-Object { $_.Text -ceq $h })) {
            $problems.Add("${p}: missing heading '$h'")
        }
    }
    foreach ($c in $Contains) {
        if (-not $raw.Contains($c)) {
            $problems.Add("${p}: missing text '$c'")
        }
    }

    foreach ($entry in $lines) {
        $text = $entry.Text -replace "${b}[^${b}]*${b}", ''
        foreach ($m in [regex]::Matches($text, '\]\(<?([^)\s>]+)>?(?:\s+"[^"]*")?\)')) {
            $target = $m.Groups[1].Value
            if ($target -match '^[a-zA-Z][a-zA-Z0-9+.-]*:') { continue }
            $file = $target
            $anchor = ''
            $hash = $target.IndexOf('#')
            if ($hash -ge 0) {
                $file = $target.Substring(0, $hash)
                $anchor = $target.Substring($hash + 1)
            }
            if ($file) {
                $resolved = Join-Path (Split-Path -Parent $abs) ([Uri]::UnescapeDataString($file))
                if (-not (Test-Path -LiteralPath $resolved)) {
                    $problems.Add("${p}:$($entry.Number): $target (no such file)")
                    continue
                }
            }
            else {
                $resolved = $abs
            }
            if ($anchor -and $resolved.EndsWith('.md', [StringComparison]::OrdinalIgnoreCase)) {
                if (-not (Test-Path -LiteralPath $resolved -PathType Leaf)) { continue }
                if (-not $anchorCache.ContainsKey($resolved)) {
                    $anchorCache[$resolved] = @(Get-Anchors $resolved)
                }
                if ($anchorCache[$resolved] -cnotcontains $anchor.ToLowerInvariant()) {
                    $problems.Add("${p}:$($entry.Number): $target (no such heading)")
                }
            }
        }
    }
}

if ($problems.Count) {
    $problems | ForEach-Object { Write-Output $_ }
    exit 1
}
Write-Output "Docs OK: $count file(s)."
exit 0
