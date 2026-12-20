param(
    [string]$RepoRoot = 'I:\vera\Oreo',
    [string[]]$Paths = @('src', 'RenderFilters', 'RenderAssets', '.github', 'docs/zh-CN', 'wasm-ext'),
    [switch]$Force,
    [switch]$CheckOnly
)

# Materialize REAL tracked files that are hidden by sparse-checkout /
# skip-worktree in the local Oreo clone.  No placeholders, no external copies,
# no reverse engineering: every file is restored from the repository's own HEAD.
# Round 56's overlay was retracted after QA showed those assets were tracked in
# HEAD all along; see specs/asset-materialization.md.
$ErrorActionPreference = 'Stop'
$repo = [System.IO.Path]::GetFullPath($RepoRoot)
if (-not (Test-Path -LiteralPath (Join-Path $repo '.git'))) { throw "not a git worktree: $repo" }
$git = 'git'
$raw = & $git -C $repo ls-files -v
if ($LASTEXITCODE -ne 0) { throw 'git ls-files -v failed' }
$skip = New-Object System.Collections.Generic.List[string]
foreach ($line in $raw) {
    if ($line.Length -lt 3 -or $line[0] -ne 'S' -or $line[1] -ne ' ') { continue }
    $rel = $line.Substring(2)
    $relNorm = $rel -replace '\\', '/'
    foreach ($prefix in $Paths) {
        $p = ($prefix -replace '\\', '/').TrimEnd('/')
        if ($relNorm -eq $p -or $relNorm.StartsWith($p + '/')) { $skip.Add($relNorm); break }
    }
}
Write-Host "materialize-assets: skip-worktree paths under selected roots = $($skip.Count) (roots: $($Paths -join ', '))"
if ($CheckOnly -or $skip.Count -eq 0) { exit 0 }

$toUpdate = New-Object System.Collections.Generic.List[string]
foreach ($rel in $skip) {
    $full = Join-Path $repo ($rel -replace '/', '\')
    $headId = (& $git -C $repo rev-parse "HEAD:$rel" 2>$null)
    if ($LASTEXITCODE -ne 0) { throw "not present in HEAD: $rel" }
    $headId = "$headId".Trim()
    if (Test-Path -LiteralPath $full) {
        $workId = (& $git -C $repo hash-object -- $full 2>$null)
        if ($LASTEXITCODE -eq 0 -and "$workId".Trim() -eq $headId) {
            $toUpdate.Add($rel)
            continue
        }
        if (-not $Force) {
            throw "skip-worktree file has different local content; refusing to overwrite (use -Force to restore HEAD): $rel"
        }
    }
    $toUpdate.Add($rel)
}
# Clear skip-worktree in batches so command lines stay short.
for ($i = 0; $i -lt $toUpdate.Count; $i += 100) {
    $batch = $toUpdate.GetRange($i, [Math]::Min(100, $toUpdate.Count - $i))
    & $git -C $repo update-index --no-skip-worktree -- @batch
    if ($LASTEXITCODE -ne 0) { throw 'git update-index --no-skip-worktree failed' }
    & $git -C $repo checkout-index -f -- @batch
    if ($LASTEXITCODE -ne 0) { throw 'git checkout-index failed' }
}
# Verify all selected paths are now present with normal tracked flags.
$verify = & $git -C $repo ls-files -v -- @($skip.ToArray())
$bad = @($verify | Where-Object { $_ -and $_.Length -ge 1 -and $_.Substring(0, 1) -eq 'S' })
if ($bad.Count -ne 0) { throw "materialization incomplete: $($bad.Count) paths still skip-worktree" }
$status = & $git -C $repo status --porcelain -- @($skip.ToArray())
if ($status) { Write-Warning "materialized paths show status changes (expected none):`n$($status -join "`n")" }
Write-Host "materialize-assets: restored $($skip.Count) real tracked paths from HEAD under $repo"
