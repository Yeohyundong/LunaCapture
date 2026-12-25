# Test the candidate archive before GitHub publishes it. No user installation or tray session is involved.
param([Parameter(Mandatory = $true)][string]$Version)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$testRoot = Join-Path $PWD ('build/update-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testRoot | Out-Null
$env:LUNA_SETTINGS_DIR = Join-Path $testRoot 'settings'
$env:LUNA_HISTORY_DIR = Join-Path $testRoot 'history'
$archive = (Resolve-Path -LiteralPath "배포/LunaCapture-$Version.zip").Path
$legacy = @{
    'Legacy2'  = 'e12fa3d1505a98b36a0087c0140cda55a51e013c'
    'Legacy21' = 'c010b62c141100bbe0e5923496be35198b872d04'
}
foreach ($name in $legacy.Keys) {
    $source = git show "$($legacy[$name]):src/LunaCapture/Services/UpdateService.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Fetch the full Git history to test old clients.' }
    $source.Replace('namespace LunaCapture.Services;', "using LunaCapture.Services;`nnamespace LunaCapture.$name;") |
        Set-Content -LiteralPath (Join-Path $testRoot "$name.cs") -Encoding utf8
}
foreach ($file in 'Lang', 'UpdateInstaller', 'UpdateService', 'ReleaseChannel', 'ReleaseNotes') {
    Copy-Item -LiteralPath "src/LunaCapture/Services/$file.cs" -Destination $testRoot
}
Copy-Item -LiteralPath 'src/LunaCapture.Maintenance/Maintenance.cs' -Destination $testRoot
Copy-Item -LiteralPath 'tools/UpdateSmoke.cs' -Destination $testRoot
Copy-Item -LiteralPath 'CHANGELOG.json' -Destination $testRoot
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup><EmbeddedResource Include="CHANGELOG.json" LogicalName="CHANGELOG.json" /></ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $testRoot 'Smoke.csproj') -Encoding utf8
dotnet run --project (Join-Path $testRoot 'Smoke.csproj') -c Release -- $archive $Version $testRoot
if ($LASTEXITCODE -ne 0) { throw 'Update compatibility test failed' }
