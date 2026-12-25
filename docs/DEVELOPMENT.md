# LunaCapture 개발과 배포

작업 전에 [작업 규칙](../AGENTS.md)과 [인수인계 문서](HANDOFF.md)를 먼저 읽으세요. 1.4.16 이하 버전이 쓰는 옛 피드백 서버는 [서버 안내](../serverless/README.md)를 따릅니다.

## 빌드와 자동 배포

버전별 변경 내역은 [CHANGELOG.json](../CHANGELOG.json)에서 관리합니다. 새 버전을 만들 때 해당 버전의 항목을 먼저 추가해야 배포 빌드가 진행됩니다. 이 기록은 실행 파일에 포함되고 ZIP에도 동봉되며 GitHub Release 설명에도 사용됩니다.

업데이트 창은 현재 버전보다 높고 대상 버전 이하인 모든 변경 내역을 최신순으로 표시합니다. 예를 들어 1.2.2에서 1.2.4로 업데이트하면 1.2.4와 1.2.3의 내역이 표시됩니다. 내역은 버전마다 카드로 나누어 보여 주며, 긴 내역은 마우스 휠, 스크롤 막대, 방향키와 Page Up/Down으로 스크롤할 수 있습니다. 트레이·편집 창 설정의 **업데이트 내역**에서 현재 버전까지의 전체 기록을 확인할 수 있습니다.

과거 기록은 소스 커밋과 공개 Release를 대조했습니다. 1.0.1 및 1.1.0~1.1.3은 개별 커밋·Release를 확인할 수 없어 항목을 만들지 않았습니다. 1.1 계열의 확인 가능한 변경은 1.1.4에 묶었고, 1.2.3 이후의 로컬 변경분은 구현 내용을 기준으로 정리했습니다. 자동 업데이트 알림을 누르거나 수동 확인에서 변경 내역을 볼 수 있으며, 자동 적용은 열린 작업 창이 끝난 뒤 진행됩니다.

필요: .NET 10 SDK, Windows용 C++ 빌드 도구(Visual Studio 데스크톱 C++ 워크로드).

```powershell
dotnet build LunaCapture.slnx
./publish.ps1
```

`publish.ps1`은 Native AOT 앱과 ZIP에 포함할 독립 도우미를 빌드하고 프로젝트 루트·`dist`·버전별 배포 폴더/ZIP을 갱신합니다.

`src/LunaCapture/LunaCapture.csproj`의 `Version`을 새 `major.minor.patch`로 올려 `main`에 푸시하면 [Release 워크플로](../.github/workflows/release.yml)가 다음 작업을 수행합니다.

1. Windows 러너에서 단일 실행 파일 및 ZIP 빌드
2. 배포 실행 파일로 주석 저장·복원, 업데이트, 피드백 검증 후 구버전 ZIP 호환과 교체·취소·복구 테스트 실행
3. 같은 버전 Release가 없다면 `v버전` Release 생성
4. EXE·라이선스 포함 ZIP·`SHA256SUMS.txt` 업로드 후 최신 Release로 게시

GitHub Actions의 수동 실행도 지원합니다. 설치본은 버전 번호가 높은 Release만 업데이트로 인식합니다. 이미 공유한 빌드에 변경이 생겼다면 다음 패치 버전으로 배포합니다. Release는 빌드와 테스트가 끝난 뒤 게시되며, 설치된 앱은 새 Release를 자동으로 받습니다. 기본 `GITHUB_TOKEN`만 사용하고 별도 PAT는 필요하지 않습니다.

자동화의 업로드 대상과 앱의 확인 경로는 같은 `Yeohyundong/LunaCapture` 저장소입니다. 저장소를 옮길 때는 `Services/ReleaseChannel.cs`도 함께 변경하세요.

테스트를 수동 실행할 때는 `LUNA_SETTINGS_DIR`·`LUNA_HISTORY_DIR`를 임시 폴더로 지정하여 실제 사용자 데이터와 분리하세요. 배포 실행 파일에 `--history-selftest 결과파일`, `--update-selftest 결과파일`을 전달할 수 있습니다.

Microsoft Store에 올릴 파일은 [Store판 안내](STORE.md)에 따라 만듭니다.

인증서 기반 코드 서명은 아직 적용하지 않았습니다. ZIP 해시 검증은 전송·파일 무결성 확인이며 Windows의 실행 파일 게시자 서명과는 별개입니다.

사진 도구의 AI 모델은 [models-1](https://github.com/Yeohyundong/LunaCapture/releases/tag/models-1) Release에 있습니다. 앱이 `releases/latest`로 새 버전을 찾으므로 이 Release는 시험판(pre-release) 표시를 유지해야 합니다. 이미 배포한 앱이 이 파일을 받으므로 지우거나 바꾸지 않습니다. 모델을 바꿀 때는 `models-2`처럼 새 Release를 만들고 `ReleaseChannel.ModelUrl`과 `PhotoModels.cs`의 크기와 해시를 함께 고칩니다.

화질 개선의 정밀 모델은 만든 사람의 [Release](https://github.com/Phhofm/models/releases/tag/4xNomosWebPhoto_RealPLKSR)에서 직접 받으며 크기와 해시로 확인합니다. 그 파일이 없어지거나 바뀌면 앱이 받지 못하므로 새 모델 Release에 원본과 고지문을 올리고 `PhotoModels.Precise`의 주소를 바꿉니다.
