# Microsoft Store용 MSIX를 만든다. 먼저 ./publish.ps1로 실행 파일을 빌드한다.
#   ./store/pack.ps1            Store에 올릴 파일 (서명하지 않음, 서명은 Microsoft가 한다)
#   ./store/pack.ps1 -Test      이 PC에서 설치해 볼 파일 (일회용 인증서로 서명)
param([switch]$Test)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)

$identity = Get-Content store/identity.json -Raw -Encoding UTF8 | ConvertFrom-Json
if (!$Test -and !$identity.ready) { throw '파트너 센터에서 앱 이름을 예약한 뒤 store/identity.json을 채우고 ready를 true로 바꾸세요.' }
$version = ([xml](Get-Content src/LunaCapture/LunaCapture.csproj -Raw -Encoding UTF8)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$exe = 'build/publish/LunaCapture.exe'
if ((Get-Item $exe).VersionInfo.FileVersion -ne "$version.0") { throw "먼저 ./publish.ps1로 $version 을 빌드하세요." }

$sdk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" | Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
if (!$sdk) { throw 'Windows SDK가 필요합니다.' }
$bin = $sdk.DirectoryName
function Run($tool) { & "$bin\$tool.exe" @args | Out-Host; if ($LASTEXITCODE) { throw "$tool 실패" } }

$out = Join-Path (Get-Location) 'build/store'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
$layout = New-Item -ItemType Directory "$out/layout"
Copy-Item $exe $layout
Copy-Item store/Assets $layout -Recurse
Copy-Item licenses/*.txt, src/LunaCapture/Emoji/NotoEmoji-LICENSE.txt, src/LunaCapture/Imaging/Notices/*.txt, THIRD-PARTY-NOTICES.md $layout
Copy-Item LICENSE "$layout/LICENSE.txt"

# Store판은 실행 코드를 나중에 내려받지 않는다. 앱과 같은 파일인지 PhotoModels.cs의 해시로 확인한다.
$models = Get-Content src/LunaCapture/Imaging/PhotoModels.cs -Raw
if ($models -notmatch 'EngineZipHash="([0-9a-f]{64})"') { throw '실행 엔진 해시를 찾지 못했습니다.' }
$zipHash = $Matches[1]
if ($models -notmatch 'Engine=new\("([^"]+)",\d+,\s*"([0-9a-f]{64})",\s*"([^"]+)"') { throw '실행 엔진 정보를 찾지 못했습니다.' }
$dll, $dllHash, $url = $Matches[1], $Matches[2], $Matches[3]
Invoke-WebRequest $url -OutFile "$out/engine.zip"
if ((Get-FileHash "$out/engine.zip").Hash -ne $zipHash) { throw '실행 엔진 ZIP이 다릅니다.' }
Expand-Archive "$out/engine.zip" "$out/engine"
Copy-Item (Get-ChildItem "$out/engine" -Recurse -Filter onnxruntime.dll).FullName "$layout/$dll"
if ((Get-FileHash "$layout/$dll").Hash -ne $dllHash) { throw '실행 엔진 DLL이 다릅니다.' }

$manifest = Get-Content store/AppxManifest.xml -Raw -Encoding UTF8
$values = @{ NAME = $identity.name; PUBLISHER = $identity.publisher; VERSION = $version
    DISPLAY_NAME = $identity.displayName; PUBLISHER_DISPLAY_NAME = $identity.publisherDisplayName }
foreach ($key in $values.Keys) { $manifest = $manifest.Replace("{$key}", [Security.SecurityElement]::Escape($values[$key])) }
[IO.File]::WriteAllText("$layout/AppxManifest.xml", $manifest)

Run makepri createconfig /cf "$out/priconfig.xml" /dq ko-KR /pv 10.0.0 /o
Run makepri new /pr $layout /cf "$out/priconfig.xml" /of "$layout/resources.pri" /mn "$layout/AppxManifest.xml" /o
$msix = "$out/LunaCapture-$version-$(if ($Test) { 'test' } else { 'store' }).msix"
Run makeappx pack /d $layout /p $msix /o

if ($Test) {
    # 개인 키는 이 컴퓨터의 저장소에서 바로 지운다. 공개 인증서만 파일로 남긴다.
    $cert = New-SelfSignedCertificate -Type Custom -Subject $identity.publisher -KeyUsage DigitalSignature -CertStoreLocation Cert:\CurrentUser\My `
        -NotAfter (Get-Date).AddMonths(3) -TextExtension '2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}'
    try {
        Run signtool sign /fd SHA256 /sha1 $cert.Thumbprint $msix
        Export-Certificate -Cert $cert -FilePath "$out/LunaCapture-test.cer" | Out-Null
    } finally { Remove-Item "Cert:\CurrentUser\My\$($cert.Thumbprint)" -DeleteKey }
}
Write-Host "완료: $msix"
