$ErrorActionPreference = 'Stop'
$root = 'I:\vera'
$missing = Get-Content (Join-Path $root 'artifacts\d19-client-missing-assets.txt') |
    Where-Object { $_ -match "couldn't read" } |
    ForEach-Object {
        if ($_ -match 'read `([^`]+)`') { ($Matches[1] -replace '\\', '/') }
    } | Sort-Object -Unique
Write-Output "missing_files=$($missing.Count)"
$branches = (Invoke-WebRequest -UseBasicParsing -TimeoutSec 30 -Uri 'https://api.github.com/repos/YuriPlanet/vera20k/branches?per_page=100').Content | ConvertFrom-Json
foreach ($b in $branches) {
    $name = $b.name
    if ($name -eq 'main') { continue }
    try {
        $uri = 'https://api.github.com/repos/YuriPlanet/vera20k/git/trees/' + $name + '?recursive=1'
        $tree = (Invoke-WebRequest -UseBasicParsing -TimeoutSec 25 -Uri $uri).Content | ConvertFrom-Json
        $paths = @($tree.tree | ForEach-Object { $_.path })
        $hits = @()
        foreach ($m in $missing) {
            $base = ($m -replace '^src/', '')
            $found = $paths | Where-Object { $_ -eq $m -or $_ -like "*$base" } | Select-Object -First 1
            if ($found) { $hits += $m }
        }
        Write-Output "$name hits=$($hits.Count)"
        if ($hits.Count -gt 0) { Write-Output ('  ' + ($hits -join ', ')) }
    } catch {
        Write-Output "$name tree_error=$($_.Exception.Message)"
    }
}
