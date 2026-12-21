# Windows PowerShell 5.1 turns redirected native stderr (cargo/dotnet progress)
# into a terminating NativeCommandError while ErrorActionPreference is Stop.
# Keep Stop for cmdlet errors that terminate on their own (throw, ConvertFrom-Json)
# and rely on the explicit $LASTEXITCODE check after every native invocation.
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$env:Path = "$env:USERPROFILE\.cargo\bin;$env:Path"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$artifacts = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null

Write-Host '=== ABI single-source generation / append-only check (Round 52) ==='
python (Join-Path $root 'tools\abi_gen\abi_gen.py') --check
if ($LASTEXITCODE -ne 0) { throw 'ABI generated files are out of date; run python tools/abi_gen/abi_gen.py' }
if (Test-Path -LiteralPath (Join-Path $root 'extensions\src\Oreo.Extensions.Sdk\Abi.cs')) { throw 'hand-written Abi.cs must not exist; raw ABI lives in generated Oreo.Extensions.Sdk.Raw/Raw/Abi.g.cs' }

Write-Host '=== Build / publish C# extension packs (NativeAOT) ==='
$apiSchemaPath = Join-Path $root 'specs\api\oreo-ext-api-v0.json'
try { $apiSchema = Get-Content -Path $apiSchemaPath -Raw | ConvertFrom-Json } catch { throw "API schema JSON invalid: $($_.Exception.Message)" }
if (-not $apiSchema.host_api -or $apiSchema.host_api.host_struct_size -ne 144) { throw 'API schema host_api host_struct_size must be 144 (Round 60 appended UiSubmit/UiPollInput/UiReset/UiScreenInfo after IniValue)' }
$abiText = Get-Content -Path (Join-Path $root 'extensions\src\Oreo.Extensions.Sdk.Raw\Raw\Abi.g.cs') -Raw
if ($abiText -notmatch 'DO NOT EDIT') { throw 'generated Raw/Abi.g.cs is missing its generated header' }
$hookConstants = @{}
foreach ($m in [regex]::Matches($abiText, 'public const uint Hook(?<name>\w+) = (?<id>\d+);')) {
    $hookConstants[[int]$m.Groups['id'].Value] = $m.Groups['name'].Value
}
foreach ($hook in $apiSchema.hooks) {
    $id = [int]$hook.id
    if (-not $hookConstants.ContainsKey($id) -or $hookConstants[$id] -ne $hook.name) {
        throw "API schema hook $id ($($hook.name)) is not mirrored by OreoAbi constant in generated Raw/Abi.g.cs"
    }
}
function Get-ConstConstants([string]$className) {
    $match = [regex]::Match($abiText, "class $className\s*\{(?s:(?<body>.*?))\n\s*\}")
    if (-not $match.Success) { throw "SDK class $className not found in generated Raw/Abi.g.cs" }
    $map = @{}
    foreach ($m in [regex]::Matches($match.Groups['body'].Value, 'public const int (?<name>\w+) = (?<id>\d+);')) {
        $map[[int]$m.Groups['id'].Value] = $m.Groups['name'].Value
    }
    return $map
}
$propertyConstants = Get-ConstConstants 'OreoProperty'
foreach ($property in $apiSchema.properties) {
    $id = [int]$property.id
    if (-not $propertyConstants.ContainsKey($id) -or $propertyConstants[$id] -ne $property.name) {
        throw "API schema property $id ($($property.name)) is not mirrored by OreoProperty in generated Raw/Abi.g.cs"
    }
}
$actionConstants = Get-ConstConstants 'OreoAction'
foreach ($action in $apiSchema.actions) {
    $id = [int]$action.id
    if (-not $actionConstants.ContainsKey($id) -or $actionConstants[$id] -ne $action.name) {
        throw "API schema action $id ($($action.name)) is not mirrored by OreoAction in generated Raw/Abi.g.cs"
    }
}
foreach ($p in 'Pack.All', 'Pack.Damage', 'Pack.Projectile', 'Pack.ActionProbe', 'Pack.FrameOnly', 'Pack.Scripts', 'Pack.TechnoOnly', 'Pack.TypeBindingOnly', 'Pack.ChainA', 'Pack.ChainB', 'Pack.Round47', 'Pack.TypedMatrix', 'Pack.ScriptsCategories', 'Pack.E2EProbe', 'Pack.ObjectExt', 'Pack.TypedIni', 'Pack.TypedIniClientProbe', 'Pack.ClientProbe', 'Pack.UiOverlay', 'Pack.ObjectExtStructured', 'Pack.ObjectExtAdvanced') {
    $proj = Join-Path $root "extensions\samples\$p"
    Push-Location $proj
    dotnet publish -c Release -r win-x64 --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $p" }
    Pop-Location
}

Write-Host '=== Rust ABI/loader crate ==='
Push-Location (Join-Path $root 'ext-native')
cargo test --offline
if ($LASTEXITCODE -ne 0) { throw 'cargo test failed' }

$packAll = Join-Path $root 'extensions\samples\Pack.All\bin\Release\net10.0\win-x64\publish\OreoPack.All.dll'
$packDamage = Join-Path $root 'extensions\samples\Pack.Damage\bin\Release\net10.0\win-x64\publish\OreoPack.Damage.dll'
$packProjectile = Join-Path $root 'extensions\samples\Pack.Projectile\bin\Release\net10.0\win-x64\publish\OreoPack.Projectile.dll'
$packChainA = Join-Path $root 'extensions\samples\Pack.ChainA\bin\Release\net10.0\win-x64\publish\OreoPack.ChainA.dll'
$packChainB = Join-Path $root 'extensions\samples\Pack.ChainB\bin\Release\net10.0\win-x64\publish\OreoPack.ChainB.dll'

$out1 = Join-Path $artifacts 'probe-pack-all.txt'
cargo run --offline --quiet --bin ext_probe -- $packAll *> $out1
if ($LASTEXITCODE -ne 0) { Get-Content $out1; throw 'Pack.All probe failed' }
if (-not (Select-String -Path $out1 -Pattern 'ShieldComponent modify callback' -Quiet)) { throw 'Host modify callback was not invoked by the Pack.All probe' }
Get-Content $out1

$out2 = Join-Path $artifacts 'probe-independent-dlls.txt'
cargo run --offline --quiet --bin ext_probe -- $packDamage $packProjectile *> $out2
if ($LASTEXITCODE -ne 0) { Get-Content $out2; throw 'independent DLL probe failed' }
Get-Content $out2

# D11 sequential multi-pack chain sample packs, each probed alone first:
# Pack.ChainA (Alpha) must handle its triggered values; Pack.ChainB
# (Beta+Gamma) must decline raw unhandled payloads and stay at baseline.
$outChainA = Join-Path $artifacts 'probe-chain-pack-a.txt'
cargo run --offline --quiet --bin ext_probe -- $packChainA *> $outChainA
if ($LASTEXITCODE -ne 0) { Get-Content $outChainA; throw 'chain pack A probe failed' }
Get-Content $outChainA
if (-not (Select-String -Path $outChainA -Pattern 'D11 chain probe alpha=True beta=False gamma=False: PASS' -Quiet)) { throw 'chain pack A probe did not run the D11 chain checks' }
# D8: Alpha echoes the appended Launch payload tail and rejects inconsistent proposals.
if (-not (Select-String -Path $outChainA -Pattern 'D8 launch payload: PASS' -Quiet)) { throw 'chain pack A probe did not run the D8 Launch payload checks' }
if (-not (Select-String -Path $outChainA -Pattern 'D8 launch result validation: PASS' -Quiet)) { throw 'chain pack A probe did not run the D8 Launch result validation checks' }
$outChainB = Join-Path $artifacts 'probe-chain-pack-b.txt'
cargo run --offline --quiet --bin ext_probe -- $packChainB *> $outChainB
if ($LASTEXITCODE -ne 0) { Get-Content $outChainB; throw 'chain pack B probe failed' }
Get-Content $outChainB
if (-not (Select-String -Path $outChainB -Pattern 'D11 chain probe alpha=False beta=True gamma=True: PASS' -Quiet)) { throw 'chain pack B probe did not run the D11 chain checks' }
# M1: Beta (C1 of Pack.ChainB) handles raw inputs and Gamma (C2) clears its
# Handled copy; the pack must still write the decision/proposal back.
if (-not (Select-String -Path $outChainB -Pattern 'M1 same-pack handled latch \(prior pack handled=False\): PASS' -Quiet)) { throw 'chain pack B probe did not run the M1 same-pack handled latch checks' }
if (-not (Select-String -Path $outChainB -Pattern 'M2 same-pack Points=null retention: PASS' -Quiet)) { throw 'chain pack B probe did not run the M2 same-pack Launch Points=null retention checks' }

$manifestAll = Join-Path $root 'extensions\samples\manifest.all.json'
$out3 = Join-Path $artifacts 'probe-manifest-all.txt'
cargo run --offline --quiet --bin ext_probe -- --manifest $manifestAll *> $out3
if ($LASTEXITCODE -ne 0) { Get-Content $out3; throw 'manifest probe failed' }
Get-Content $out3

$manifestIndependent = Join-Path $root 'extensions\samples\manifest.independent.json'
$out4 = Join-Path $artifacts 'probe-manifest-independent.txt'
cargo run --offline --quiet --bin ext_probe -- --manifest $manifestIndependent *> $out4
if ($LASTEXITCODE -ne 0) { Get-Content $out4; throw 'independent manifest probe failed' }
Get-Content $out4

$manifestSpec = Join-Path $root 'extensions\samples\manifest.spec.json'
$outSpec = Join-Path $artifacts 'probe-manifest-spec.txt'
cargo run --offline --quiet --bin ext_probe -- --manifest $manifestSpec *> $outSpec
if ($LASTEXITCODE -ne 0) { Get-Content $outSpec; throw 'spec manifest probe failed' }
Get-Content $outSpec

function Assert-ManifestRejected([string]$name, [string]$json, [string]$pattern) {
    $manifest = Join-Path $root "extensions\samples\$name"
    Set-Content -Path $manifest -Value $json -Encoding utf8
    $out = Join-Path $artifacts "$name.out.txt"
    # Negative manifests make ext_probe exit non-zero and report the reason on
    # stderr. Windows PowerShell 5.1 turns native stderr into a terminating
    # NativeCommandError under $ErrorActionPreference='Stop', so relax it only
    # for this expected-failure invocation and check $LASTEXITCODE ourselves.
    $previousErrorAction = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    cargo run --offline --quiet --bin ext_probe -- --manifest $manifest *> $out
    $code = $LASTEXITCODE
    $ErrorActionPreference = $previousErrorAction
    Remove-Item -Force $manifest -ErrorAction SilentlyContinue
    if ($code -eq 0) { Get-Content $out; throw "negative manifest $name unexpectedly passed" }
    if (-not (Select-String -Path $out -Pattern $pattern -Quiet)) { Get-Content $out; throw "negative manifest $name did not report $pattern" }
    Write-Host "negative manifest check PASS: $name"
}

$packRel = 'Pack.All/bin/Release/net10.0/win-x64/publish/OreoPack.All.dll'
Assert-ManifestRejected 'manifest.bad-components.tmp.json' (@{
    schema = 1; trust = 'trusted';
    components = @(@{ id = 'bogus.component'; version = '1.0.0'; schema = 1 });
    runtimes = @(@{ kind = 'nativeaot-pack'; path = $packRel })
} | ConvertTo-Json -Depth 8) 'manifest components mismatch'
Assert-ManifestRejected 'manifest.untrusted.tmp.json' (@{
    schema = 1; trust = 'untrusted';
    runtimes = @(@{ kind = 'nativeaot-pack'; path = $packRel })
} | ConvertTo-Json -Depth 8) 'untrusted native extension'
Assert-ManifestRejected 'manifest.escape.tmp.json' (@{
    schema = 1; trust = 'trusted';
    runtimes = @(@{ kind = 'nativeaot-pack'; path = '../Pack.All/bin/Release/net10.0/win-x64/publish/OreoPack.All.dll' })
} | ConvertTo-Json -Depth 8) 'path escapes its directory'
Assert-ManifestRejected 'manifest.bad-sha.tmp.json' (@{
    schema = 1; trust = 'trusted';
    components = @(
        @{ id = 'demo.damage.shield'; version = '1.0.0'; schema = 1 },
        @{ id = 'demo.projectile.behavior'; version = '1.0.0'; schema = 1 });
    runtimes = @(@{ kind = 'nativeaot-pack'; path = $packRel; sha256 = ('0' * 64) })
} | ConvertTo-Json -Depth 8) 'manifest sha256 mismatch'

$packAllHash = (Get-FileHash $packAll -Algorithm SHA256).Hash.ToLower()
$hashManifest = Join-Path $root 'extensions\samples\manifest.hash.test.json'
$hashJson = @"
{
  "schema": 1,
  "trust": "trusted",
  "components": [
    { "id": "demo.damage.shield", "version": "1.0.0", "schema": 1 },
    { "id": "demo.projectile.behavior", "version": "1.0.0", "schema": 1 }
  ],
  "runtimes": [
    {
      "kind": "nativeaot-pack",
      "path": "Pack.All/bin/Release/net10.0/win-x64/publish/OreoPack.All.dll",
      "sha256": "$packAllHash"
    }
  ]
}
"@
Set-Content -Path $hashManifest -Value $hashJson -Encoding utf8
$outHash = Join-Path $artifacts 'probe-manifest-sha256.txt'
cargo run --offline --quiet --bin ext_probe -- --manifest $hashManifest *> $outHash
if ($LASTEXITCODE -ne 0) { Get-Content $outHash; throw 'sha256 manifest probe failed' }
Get-Content $outHash
Remove-Item -Force $hashManifest

$modsRoot = Join-Path $artifacts 'Mods'
$modExt = Join-Path $modsRoot 'DemoMod\extensions'
$modRuntime = Join-Path $modExt 'win-x64'
New-Item -ItemType Directory -Force -Path $modRuntime | Out-Null
Copy-Item -Force $packAll (Join-Path $modRuntime 'OreoPack.All.dll')
$modManifest = @"
{
  "schema": 1,
  "id": "com.example.demo-mod",
  "name": "Demo Mod",
  "version": "0.1.0",
  "trust": "trusted",
  "components": [
    { "id": "demo.damage.shield", "version": "1.0.0", "schema": 1 },
    { "id": "demo.projectile.behavior", "version": "1.0.0", "schema": 1 }
  ],
  "runtimes": {
    "win-x64": { "kind": "nativeaot-pack", "path": "win-x64/OreoPack.All.dll", "sha256": "$packAllHash" }
  }
}
"@
Set-Content -Path (Join-Path $modExt 'manifest.json') -Value $modManifest -Encoding utf8
$outMods = Join-Path $artifacts 'probe-mods-dir.txt'
cargo run --offline --quiet --bin ext_probe -- --mods-dir $modsRoot *> $outMods
if ($LASTEXITCODE -ne 0) { Get-Content $outMods; throw 'mods-dir probe failed' }
Get-Content $outMods

foreach ($probeOut in @($out1, $out2, $out3, $out4, $outSpec, $outHash, $outMods)) {
    if (Test-Path $probeOut) {
        if (Select-String -Path $probeOut -Pattern 'bound-filter-leak' -Quiet) {
            throw "hook binding filter leaked in $probeOut"
        }
    }
}

Write-Host '=== CoreCLR managed host prototype ==='
$packCoreClrProj = Join-Path $root 'extensions\samples\Pack.CoreClr\Pack.CoreClr.csproj'
dotnet build $packCoreClrProj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr build failed' }
$packCoreClrDamageProj = Join-Path $root 'extensions\samples\Pack.CoreClr.Damage\Pack.CoreClr.Damage.csproj'
dotnet build $packCoreClrDamageProj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr.Damage build failed' }
$packCoreClrProjectileProj = Join-Path $root 'extensions\samples\Pack.CoreClr.Projectile\Pack.CoreClr.Projectile.csproj'
dotnet build $packCoreClrProjectileProj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr.Projectile build failed' }
$packCoreClrChainAProj = Join-Path $root 'extensions\samples\Pack.CoreClr.ChainA\Pack.CoreClr.ChainA.csproj'
dotnet build $packCoreClrChainAProj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr.ChainA build failed' }
$packCoreClrChainBProj = Join-Path $root 'extensions\samples\Pack.CoreClr.ChainB\Pack.CoreClr.ChainB.csproj'
dotnet build $packCoreClrChainBProj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr.ChainB build failed' }
$packCoreClrRound47Proj = Join-Path $root 'extensions\samples\Pack.CoreClr.Round47\Pack.CoreClr.Round47.csproj'
dotnet build $packCoreClrRound47Proj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr.Round47 build failed' }
$packCoreClrObjectExtProj = Join-Path $root 'extensions\samples\Pack.CoreClr.ObjectExt\Pack.CoreClr.ObjectExt.csproj'
dotnet build $packCoreClrObjectExtProj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr.ObjectExt build failed' }
$packCoreClrTypedIniProj = Join-Path $root 'extensions\samples\Pack.CoreClr.TypedIni\Pack.CoreClr.TypedIni.csproj'
dotnet build $packCoreClrTypedIniProj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr.TypedIni build failed' }
$packCoreClrE2EProbeProj = Join-Path $root 'extensions\samples\Pack.CoreClr.E2EProbe\Pack.CoreClr.E2EProbe.csproj'
dotnet build $packCoreClrE2EProbeProj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr.E2EProbe build failed' }
$packCoreClrClientProbeProj = Join-Path $root 'extensions\samples\Pack.CoreClr.ClientProbe\Pack.CoreClr.ClientProbe.csproj'
dotnet build $packCoreClrClientProbeProj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr.ClientProbe build failed' }
$packCoreClrUiOverlayProj = Join-Path $root 'extensions\samples\Pack.CoreClr.UiOverlay\Pack.CoreClr.UiOverlay.csproj'
dotnet build $packCoreClrUiOverlayProj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr.UiOverlay build failed' }
$packCoreClrObjectExtStructuredProj = Join-Path $root 'extensions\samples\Pack.CoreClr.ObjectExtStructured\Pack.CoreClr.ObjectExtStructured.csproj'
dotnet build $packCoreClrObjectExtStructuredProj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Pack.CoreClr.ObjectExtStructured build failed' }
$hostProj = Join-Path $root 'extensions\samples\CoreClrHost\CoreClrHost.csproj'
dotnet build $hostProj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'CoreClrHost build failed' }
$hostDll = Join-Path $root 'extensions\samples\CoreClrHost\bin\Release\net10.0\Oreo.CoreClrHost.dll'
$packCoreClrDll = Join-Path $root 'extensions\samples\Pack.CoreClr\bin\Release\net10.0\OreoPack.CoreClr.dll'
$out5 = Join-Path $artifacts 'coreclr-host.txt'
$env:OREO_UI_PREVIEW = Join-Path $artifacts 'ui-preview.ppm'
$env:OREO_UI_PREVIEW_CLICK = Join-Path $artifacts 'ui-preview-clicked.ppm'
dotnet $hostDll $packCoreClrDll *> $out5
if ($LASTEXITCODE -ne 0) { Get-Content $out5; throw 'CoreCLR host probe failed' }
Get-Content $out5
if (Select-String -Path $out5 -Pattern 'bound-filter-leak' -Quiet) { throw 'hook binding filter leaked in CoreCLR host (generated dispatch)' }
if (-not (Test-Path (Join-Path $artifacts 'ui-preview.ppm'))) { throw 'ui preview was not written' }
if (-not (Test-Path (Join-Path $artifacts 'ui-preview-clicked.ppm'))) { throw 'ui clicked preview was not written' }
if (-not (Select-String -Path $out5 -Pattern 'ui prototype:.*hit=button.*clicked=True clicks=1 text=Toggled' -Quiet)) { throw 'UI interaction did not hover/click/toggle Toggle button' }
if (-not (Select-String -Path $out5 -Pattern 'ui prototype keyboard: focused=button clicked=True clicks=1 text=Toggled' -Quiet)) { throw 'UI keyboard Tab/Enter focus activation failed' }
$out6 = Join-Path $artifacts 'coreclr-manifest.txt'
$coreClrManifest = Join-Path $root 'extensions\samples\manifest.coreclr.json'
dotnet $hostDll --manifest $coreClrManifest *> $out6
if ($LASTEXITCODE -ne 0) { Get-Content $out6; throw 'CoreCLR manifest probe failed' }
Get-Content $out6
if (Select-String -Path $out6 -Pattern 'bound-filter-leak' -Quiet) { throw 'hook binding filter leaked in CoreCLR manifest run' }
Remove-Item Env:OREO_UI_PREVIEW -ErrorAction SilentlyContinue
Remove-Item Env:OREO_UI_PREVIEW_CLICK -ErrorAction SilentlyContinue

Write-Host '=== Round 57 strongly typed INI managed probe ==='
$typedIniProbeProj = Join-Path $root 'extensions\samples\TypedIniProbe\TypedIniProbe.csproj'
$typedIniProbeLog = Join-Path $artifacts 'typed-ini-probe.txt'
dotnet run --project $typedIniProbeProj -c Release *> $typedIniProbeLog
$typedIniProbeCode = $LASTEXITCODE
Get-Content $typedIniProbeLog | Select-String -Pattern '^(PASS|FAIL) |^typed ini probe:|^TYPED INI PROBE' | ForEach-Object { Write-Host $_.Line }
if ($typedIniProbeCode -ne 0) { Get-Content $typedIniProbeLog -Tail 60; throw 'typed INI managed probe failed (defaults/typing/range/enum/host errors/cache identity)' }
if (-not (Select-String -Path $typedIniProbeLog -Pattern '^typed ini probe: \d+ passed, 0 failed$' -Quiet)) { Get-Content $typedIniProbeLog -Tail 60; throw 'typed INI managed probe did not report all checks passing' }
if (-not (Select-String -Path $typedIniProbeLog -Pattern '^TYPED INI PROBE OK$' -Quiet)) { Get-Content $typedIniProbeLog -Tail 60; throw 'typed INI managed probe did not finish OK' }

Write-Host '=== UI Phase A headless bridge ==='
$uiHeadlessProj = Join-Path $root 'extensions\samples\UiHeadless\UiHeadless.csproj'
$uiHeadlessOut = Join-Path $artifacts 'ui-headless'
if (Test-Path $uiHeadlessOut) { Remove-Item -Recurse -Force $uiHeadlessOut }
$uiHeadlessLog = Join-Path $artifacts 'ui-headless.txt'
dotnet run --project $uiHeadlessProj -c Release -- --out $uiHeadlessOut *> $uiHeadlessLog
if ($LASTEXITCODE -ne 0) { Get-Content $uiHeadlessLog -Tail 40; throw 'UI Phase A headless bridge probe failed' }
Get-Content $uiHeadlessLog
if (-not (Select-String -Path $uiHeadlessLog -Pattern '^ui headless: \d+ passed, 0 failed$' -Quiet)) { throw 'UI Phase A headless bridge checks did not all pass' }
if (-not (Select-String -Path $uiHeadlessLog -Pattern '^ui headless: OK$' -Quiet)) { throw 'UI Phase A headless bridge did not finish OK' }
foreach ($uiArtifact in @('ui-headless-normal.ppm', 'ui-headless-clicked.ppm', 'ui-headless-submit-initial.vui')) {
    if (-not (Test-Path (Join-Path $uiHeadlessOut $uiArtifact))) { throw "UI Phase A artifact missing: $uiArtifact" }
}

Write-Host '=== Native CoreCLR bridge prototype ==='
$bridgeProj = Join-Path $root 'ext-coreclr-bridge'
  Push-Location $bridgeProj
  cargo build --release --offline 2>&1 | Out-Host
  if ($LASTEXITCODE -ne 0) { throw 'CoreCLR bridge build failed' }
  cargo test --offline 2>&1 | Out-Host
  if ($LASTEXITCODE -ne 0) { throw 'CoreCLR bridge unit tests failed' }
  Pop-Location
  $bridgeDll = Join-Path $bridgeProj 'target\release\oreo_coreclr_bridge.dll'
$bridgeSamplesDir = Join-Path $root 'extensions\samples\bridge'
New-Item -ItemType Directory -Force -Path $bridgeSamplesDir | Out-Null
Copy-Item -Force $bridgeDll (Join-Path $bridgeSamplesDir 'oreo_coreclr_bridge.dll')
$env:OREO_CORECLR_PACK = $packCoreClrDll
$env:OREO_CORECLR_RUNTIMECONFIG = Join-Path (Split-Path $packCoreClrDll) 'OreoPack.CoreClr.runtimeconfig.json'
$outBridge = Join-Path $artifacts 'probe-coreclr-bridge.txt'
cargo run --offline --quiet --bin ext_probe -- $bridgeDll *> $outBridge
$bridgeExit = $LASTEXITCODE
Remove-Item Env:OREO_CORECLR_PACK -ErrorAction SilentlyContinue
Remove-Item Env:OREO_CORECLR_RUNTIMECONFIG -ErrorAction SilentlyContinue
if ($bridgeExit -ne 0) { Get-Content $outBridge; throw 'native CoreCLR bridge probe failed' }
Get-Content $outBridge
if (Select-String -Path $outBridge -Pattern 'bound-filter-leak' -Quiet) { throw 'hook binding filter leaked through native CoreCLR bridge' }
$bridgeManifest = Join-Path $root 'extensions\samples\manifest.coreclr.bridge.json'
$outBridgeManifest = Join-Path $artifacts 'probe-manifest-coreclr-bridge.txt'
cargo run --offline --quiet --bin ext_probe -- --manifest $bridgeManifest *> $outBridgeManifest
if ($LASTEXITCODE -ne 0) { Get-Content $outBridgeManifest; throw 'manifest CoreCLR bridge probe failed' }
Get-Content $outBridgeManifest
if (Select-String -Path $outBridgeManifest -Pattern 'bound-filter-leak' -Quiet) { throw 'hook binding filter leaked through manifest CoreCLR bridge' }

Write-Host '=== Multi-pack CoreCLR bridge prototype ==='
$packCoreClrDamageDll = Join-Path $root 'extensions\samples\Pack.CoreClr.Damage\bin\Release\net10.0\OreoPack.CoreClr.Damage.dll'
$packCoreClrProjectileDll = Join-Path $root 'extensions\samples\Pack.CoreClr.Projectile\bin\Release\net10.0\OreoPack.CoreClr.Projectile.dll'
$env:OREO_CORECLR_PACK = "$packCoreClrDamageDll;$packCoreClrProjectileDll"
$env:OREO_CORECLR_RUNTIMECONFIG = Join-Path (Split-Path $packCoreClrDamageDll) 'OreoPack.CoreClr.Damage.runtimeconfig.json'
$outBridgeMulti = Join-Path $artifacts 'probe-coreclr-bridge-multipack.txt'
cargo run --offline --quiet --bin ext_probe -- $bridgeDll *> $outBridgeMulti
$multiExit = $LASTEXITCODE
Remove-Item Env:OREO_CORECLR_PACK -ErrorAction SilentlyContinue
Remove-Item Env:OREO_CORECLR_RUNTIMECONFIG -ErrorAction SilentlyContinue
if ($multiExit -ne 0) { Get-Content $outBridgeMulti; throw 'multi-pack CoreCLR bridge probe failed' }
Get-Content $outBridgeMulti
if (-not (Select-String -Path $outBridgeMulti -Pattern 'components=2' -Quiet)) { throw 'multi-pack bridge did not expose both components' }
if (-not (Select-String -Path $outBridgeMulti -Pattern 'save/load determinism: PASS' -Quiet)) { throw 'multi-pack bridge state did not roundtrip' }
if (Select-String -Path $outBridgeMulti -Pattern 'bound-filter-leak' -Quiet) { throw 'hook binding filter leaked through multi-pack CoreCLR bridge' }
$multiManifest = Join-Path $root 'extensions\samples\manifest.coreclr.multipack.json'
$outBridgeMultiManifest = Join-Path $artifacts 'probe-manifest-coreclr-bridge-multipack.txt'
cargo run --offline --quiet --bin ext_probe -- --manifest $multiManifest *> $outBridgeMultiManifest
if ($LASTEXITCODE -ne 0) { Get-Content $outBridgeMultiManifest; throw 'manifest multi-pack CoreCLR bridge probe failed' }
Get-Content $outBridgeMultiManifest
if (-not (Select-String -Path $outBridgeMultiManifest -Pattern 'components=2' -Quiet)) { throw 'manifest multi-pack bridge did not expose both components' }
if (-not (Select-String -Path $outBridgeMultiManifest -Pattern 'save/load determinism: PASS' -Quiet)) { throw 'manifest multi-pack bridge state did not roundtrip' }
if (Select-String -Path $outBridgeMultiManifest -Pattern 'bound-filter-leak' -Quiet) { throw 'hook binding filter leaked through manifest multi-pack CoreCLR bridge' }

# D11 sequential chain through the real two-pack CoreCLR bridge: the bridge
# dispatches Pack.CoreClr.ChainA then Pack.CoreClr.ChainB (Beta, Gamma) in
# manifest packs order; ext_probe checks the exact chained outcomes.
$chainManifest = Join-Path $root 'extensions\samples\manifest.coreclr.chain.json'
$outChainBridge = Join-Path $artifacts 'probe-chain-coreclr-bridge.txt'
cargo run --offline --quiet --bin ext_probe -- --manifest $chainManifest *> $outChainBridge
if ($LASTEXITCODE -ne 0) { Get-Content $outChainBridge; throw 'multi-pack sequential chain CoreCLR bridge probe failed' }
Get-Content $outChainBridge
if (-not (Select-String -Path $outChainBridge -Pattern 'components=3' -Quiet)) { throw 'chain bridge did not expose all three chain components' }
if (-not (Select-String -Path $outChainBridge -Pattern 'D11 chain probe alpha=True beta=True gamma=True: PASS' -Quiet)) { throw 'chain bridge did not run the D11 chain checks' }
# M1 same-pack latch with a prior handling pack and D8 Launch payload/result checks.
if (-not (Select-String -Path $outChainBridge -Pattern 'M1 same-pack handled latch \(prior pack handled=True\): PASS' -Quiet)) { throw 'chain bridge did not run the M1 same-pack handled latch checks' }
if (-not (Select-String -Path $outChainBridge -Pattern 'D8 launch payload: PASS' -Quiet)) { throw 'chain bridge did not run the D8 Launch payload checks' }
if (-not (Select-String -Path $outChainBridge -Pattern 'D8 launch result validation: PASS' -Quiet)) { throw 'chain bridge did not run the D8 Launch result validation checks' }
if (-not (Select-String -Path $outChainBridge -Pattern 'M2 same-pack Points=null retention: PASS' -Quiet)) { throw 'chain bridge did not run the M2 same-pack Launch Points=null retention checks' }
if (-not (Select-String -Path $outChainBridge -Pattern 'save/load determinism: PASS' -Quiet)) { throw 'chain bridge state did not roundtrip' }
if (Select-String -Path $outChainBridge -Pattern 'bound-filter-leak' -Quiet) { throw 'hook binding filter leaked through chain CoreCLR bridge' }

Write-Host '=== Package CoreCLR multi-pack extension layout ==='
$distDir = Join-Path $artifacts 'dist\OreoSampleCoreClr'
if (Test-Path $distDir) { Remove-Item -Recurse -Force $distDir }
New-Item -ItemType Directory -Force -Path (Join-Path $distDir 'packs\damage'), (Join-Path $distDir 'packs\projectile'), (Join-Path $distDir 'bridge') | Out-Null
Copy-Item -Force (Join-Path $root 'extensions\samples\Pack.CoreClr.Damage\bin\Release\net10.0\*') (Join-Path $distDir 'packs\damage')
Copy-Item -Force (Join-Path $root 'extensions\samples\Pack.CoreClr.Projectile\bin\Release\net10.0\*') (Join-Path $distDir 'packs\projectile')
Copy-Item -Force $bridgeDll (Join-Path $distDir 'bridge\oreo_coreclr_bridge.dll')
$distManifest = @{
    schema = 1
    id = 'com.example.oreo-samples-dist'
    name = 'Oreo C# extension samples (CoreCLR packaged layout)'
    version = '0.1.0'
    components = @(
        @{ id = 'demo.damage.shield'; version = '1.0.0'; schema = 1 },
        @{ id = 'demo.projectile.behavior'; version = '1.0.0'; schema = 1 }
    )
    runtimes = @{
        coreclr = @{
            kind = 'coreclr'
            packs = @(
                'packs/damage/OreoPack.CoreClr.Damage.dll',
                'packs/projectile/OreoPack.CoreClr.Projectile.dll'
            )
            bridge = 'bridge/oreo_coreclr_bridge.dll'
        }
    }
    trust = 'trusted'
    permissions = @()
}
Set-Content -Path (Join-Path $distDir 'manifest.json') -Value ($distManifest | ConvertTo-Json -Depth 10) -Encoding utf8
$outDist = Join-Path $artifacts 'probe-coreclr-dist.txt'
cargo run --offline --quiet --bin ext_probe -- --manifest (Join-Path $distDir 'manifest.json') *> $outDist
if ($LASTEXITCODE -ne 0) { Get-Content $outDist; throw 'packaged CoreCLR multi-pack probe failed' }
Get-Content $outDist
if (-not (Select-String -Path $outDist -Pattern 'components=2' -Quiet)) { throw 'packaged layout did not expose both components' }
if (-not (Select-String -Path $outDist -Pattern 'save/load determinism: PASS' -Quiet)) { throw 'packaged layout state did not roundtrip' }
if (Select-String -Path $outDist -Pattern 'bound-filter-leak' -Quiet) { throw 'hook binding filter leaked through packaged CoreCLR layout' }

Pop-Location
Write-Host '=== ALL BUILD AND PROBE CHECKS PASSED ==='
