# Microsoft Store판

GitHub 배포판과 같은 `LunaCapture.exe`를 MSIX로 묶는다. 코드가 따로 갈라지지 않으며 `Services/StorePackage.cs`의 `IsPackaged`로 실행 중에 구분한다.

## 다르게 동작하는 부분

| 항목 | GitHub판 | Store판 |
| --- | --- | --- |
| 설치와 제거 | 앱의 설치 창과 제거 창 | Windows가 처리 |
| 업데이트 | GitHub에서 직접 확인하고 교체 | Microsoft Store가 처리. 앱의 버튼은 Store를 연다 |
| 자동 실행 | Run 레지스트리 | 매니페스트의 시작 작업 `LunaCaptureStartup`. 사용자가 Windows 설정에서 끄면 앱이 다시 켤 수 없어 설정 화면을 연다 |
| 사진 도구의 실행 엔진 | 처음 쓸 때 내려받음 | 패키지에 포함. 모델 파일만 내려받음 |
| 새 사용자의 설정과 기록 | `%APPDATA%`, `%LOCALAPPDATA%`의 `LunaCapture` | Windows가 만든 앱 전용 폴더. **앱을 제거하면 함께 지워진다** |

GitHub판을 쓰던 PC에서는 기존 설정과 기록을 이어서 쓰고, 예전 설치본을 정리하라는 안내를 한 번 보인다. 이때 기존 폴더에 저장한 설정과 기록은 Store판을 제거해도 남는다.

패키지는 한국어와 영어를 지원한다고 표시한다(`AppxManifest.xml`의 `Resources`). 화면 문구는 리소스 파일이 아니라 앱 코드에서 고르므로 Store판과 GitHub판의 언어 동작이 같다.

## 만들기

```powershell
./publish.ps1
./store/pack.ps1 -Test   # 이 PC에서 설치해 볼 파일
./store/pack.ps1         # Store에 올릴 파일
```

결과는 `build/store`에 생긴다. Store에 올릴 파일은 서명하지 않으며 Microsoft가 서명한다. 시험용 파일은 일회용 인증서로 서명한다.

시험용 파일을 설치하려면 관리자 PowerShell에서 인증서를 먼저 등록한다. 시험이 끝나면 앱과 인증서를 지운다.

```powershell
Import-Certificate LunaCapture-test.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
Add-AppxPackage LunaCapture-1.4.14-test.msix

Get-AppxPackage LunaCapture.Test | Remove-AppxPackage
Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Subject -eq 'CN=LunaCapture Test' | Remove-Item
```

## 처음 올리기

1. 파트너 센터에 개인 개발자로 등록하고 앱 이름을 예약한다.
2. **제품 ID** 화면의 값을 `store/identity.json`에 옮긴다. `Package/Identity/Name`은 `name`, `Package/Identity/Publisher`는 `publisher`, `Package/Properties/PublisherDisplayName`은 `publisherDisplayName`이다. `ready`를 `true`로 바꾼다.
3. `./store/pack.ps1`로 만든 MSIX를 올린다.
4. 한국어(대한민국) 목록에 [소개 글](../store/listing.md)과 `store/screenshots`의 이미지를 넣고, 영어(미국) 목록에 [영어 소개 글](../store/listing.en.md)과 영어 화면을 넣어 제출한다. 영어 스크린샷은 아직 없다.
5. 공개되면 `site/index.html`과 README의 내려받기 주소를 Store로 바꾼다.

게시한 뒤에는 `StorePackage.OpenUpdates`로 여는 Store 화면과 자동 실행을 실제 Store 설치본에서 다시 확인한다. 이후 버전은 GitHub 배포를 마친 뒤 같은 버전으로 MSIX를 만들어 올린다.

## 확인한 내용 (1.4.14, 2026-12-25)

GitHub의 Windows Server 러너에서 시험용 파일로 확인했다.

- 설치, 실행, 제거. `--store-selftest 결과파일`로 자체 설치 끔, 자동 실행 켜고 끄기, 설정과 기록 저장, 포함된 엔진으로 화질 개선을 검사했다.
- GitHub판이 있던 환경에서 기존 기록 3개를 읽고, Store판을 제거한 뒤에도 설정과 기록이 남았다.
- 처음 쓰는 환경에서 첫 실행 안내가 열리고, 제거하면 설정과 기록이 모두 지워졌다.
- Windows 앱 인증 키트 전체 결과 통과. 선택 항목인 Blocked executables는 실패로 표시된다. 다른 프로그램을 여는 API를 쓴다는 내용이며 Windows S 모드에서만 문제가 될 수 있다.

확인하지 못한 것: 일반 사용자 PC(Windows 10, 11)에서 직접 조작, 로그인할 때 실제 자동 실행, Store를 거친 업데이트.

## 홈페이지 초안

`site/index.html`은 소개 홈페이지 초안이며 아직 공개하지 않았다. 글꼴 파일은 페이지에 나오는 글자만 남긴 것이라 문구를 바꾸면 다시 만들어야 한다.

```bash
for w in Regular Bold; do python -m fontTools.subset src/LunaCapture/Fonts/LunaSans-$w.ttf --text-file=site/index.html --unicodes=20-7e --flavor=woff2 --layout-features='*' --output-file=site/luna-${w,}.woff2; done
```
