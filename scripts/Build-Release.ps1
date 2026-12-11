param([string]$DalamudRef)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path $PSScriptRoot -Parent)
$buildArgs = @()
if ($DalamudRef) { $buildArgs += "-p:DalamudRef=$DalamudRef" }
dotnet build .\Probe\Probe.csproj -c Release --nologo -v minimal -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'Probe build failed.' }
dotnet .\Probe\bin\Release\net10.0-windows\Probe.dll
if ($LASTEXITCODE -ne 0) { throw 'Probe self-test failed.' }
dotnet build .\EdgeBatteryHUD\EdgeBatteryHUD.csproj -c Release --nologo -v minimal -p:NuGetAudit=false @buildArgs
if ($LASTEXITCODE -ne 0) { throw 'Plugin build failed.' }
$out = Join-Path $PWD 'EdgeBatteryHUD\bin\Release\net10.0-windows'
$dll = Join-Path $out 'EdgeBatteryHUD.dll'
$manifest = Join-Path $out 'EdgeBatteryHUD.json'
$metadata = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
$repo = @(Get-Content -LiteralPath .\repo.json -Raw | ConvertFrom-Json)
$version = [Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString()
if ($repo.Count -ne 1 -or $metadata.AssemblyVersion -ne $version -or $repo[0].AssemblyVersion -ne $version -or
    $repo[0].DalamudApiLevel -ne $metadata.DalamudApiLevel -or $repo[0].InternalName -ne $metadata.InternalName) {
    throw 'Assembly, in-package manifest, and repository manifest must match.'
}
New-Item -ItemType Directory -Path .\release -Force | Out-Null
$zip = Join-Path $PWD 'release\latest.zip'
Compress-Archive -LiteralPath $dll,$manifest -DestinationPath $zip -Force
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    $entries = @($archive.Entries | ForEach-Object FullName | Sort-Object)
    if (($entries -join ',') -ne 'EdgeBatteryHUD.dll,EdgeBatteryHUD.json') { throw 'Invalid ZIP layout.' }
} finally { $archive.Dispose() }
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $PWD 'release\SHA256SUMS.txt'), "$hash  latest.zip" + [Environment]::NewLine)
Write-Output "Verified latest.zip: $version, API $($metadata.DalamudApiLevel), SHA-256 $hash"