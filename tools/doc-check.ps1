#requires -Version 5.1
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$exclude = @('.git', '.build', '.vs', 'build', 'dist', 'bin', 'obj', 'node_modules', '.deps', '发布包')
$mdFiles = Get-ChildItem -LiteralPath $repoRoot -Recurse -File -Filter '*.md' | Where-Object {
    $parts = $_.FullName.Substring($repoRoot.Length).TrimStart('\', '/') -split '[\\/]'
    $skip = $false
    foreach ($part in $parts) { if ($exclude -contains $part) { $skip = $true; break } }
    -not $skip
}

$errors = New-Object System.Collections.Generic.List[string]
$linkCount = 0

foreach ($file in $mdFiles) {
    $relative = $file.FullName.Substring($repoRoot.Length).TrimStart('\', '/')
    $lines = [System.IO.File]::ReadAllLines($file.FullName, [System.Text.Encoding]::UTF8)
    $inFence = $false
    $fenceMarker = ''
    for ($i = 0; $i -lt $lines.Length; $i++) {
        $line = $lines[$i]
        if ($line -match '^\s*(`{3,}|~{3,})') {
            $marker = $Matches[1].Substring(0, 3)
            if (-not $inFence) { $inFence = $true; $fenceMarker = $marker }
            elseif ($marker -eq $fenceMarker) { $inFence = $false }
            continue
        }
        if ($inFence) { continue }
        $clean = [regex]::Replace($line, '`[^`]*`', '')
        foreach ($match in [regex]::Matches($clean, '!?\[[^\]]*\]\(([^)]+)\)')) {
            $target = $match.Groups[1].Value.Trim()
            if ($target.StartsWith('<')) {
                $close = $target.IndexOf('>')
                if ($close -gt 1) { $target = $target.Substring(1, $close - 1) }
            } else {
                $target = ($target -split '\s+', 2)[0]
            }
            if ($target -match '^(https?://|ftp://|mailto:|data:|#)' -or [string]::IsNullOrWhiteSpace($target)) { continue }
            $linkCount++
            $pathPart = ($target -split '#', 2)[0]
            if ([string]::IsNullOrWhiteSpace($pathPart) -or $pathPart.StartsWith('/')) { continue }
            $pathPart = [Uri]::UnescapeDataString($pathPart)
            $candidate = [System.IO.Path]::GetFullPath((Join-Path $file.DirectoryName $pathPart))
            if (-not (Test-Path -LiteralPath $candidate)) {
                $errors.Add("${relative}:$($i + 1): 链接目标不存在: $target")
            }
        }
    }

    $text = [System.IO.File]::ReadAllText($file.FullName, [System.Text.Encoding]::UTF8)
    if ($relative -match '^docs/dev/(README|architecture|testing|subsystems/[^/]+)\.md$') {
        if ($text -notmatch '(?m)^> 最近核对：') { $errors.Add("${relative}: 缺少最近核对元数据") }
    }
    if ($text -match 'docs/dev/(DEV-NOTES\.md|SOURCES\.md|REF-[^\s`)]+\.md)|docs/changelog/') {
        $errors.Add("${relative}: 仍引用已迁移的旧文档路径")
    }
}

$legacyPaths = @('docs/dev/DEV-NOTES.md', 'docs/dev/SOURCES.md', 'docs/changelog')
foreach ($legacy in $legacyPaths) {
    if (Test-Path -LiteralPath (Join-Path $repoRoot $legacy)) { $errors.Add("旧文档仍存在: $legacy") }
}
foreach ($oldRef in Get-ChildItem -LiteralPath (Join-Path $repoRoot 'docs/dev') -File -Filter 'REF-*.md' -ErrorAction SilentlyContinue) {
    $errors.Add("旧 REF 文档仍存在: docs/dev/$($oldRef.Name)")
}

if ($errors.Count -gt 0) {
    Write-Host "doc-check: FAILED ($($errors.Count) issue(s))" -ForegroundColor Red
    foreach ($err in $errors) { Write-Host " - $err" }
    exit 1
}
Write-Host "doc-check: OK ($($mdFiles.Count) markdown file(s), $linkCount relative link(s))"
