# LunaCapture 에이전트 작업 규칙

먼저 [인수인계](docs/HANDOFF.md), [README](README.md), [변경 이력](CHANGELOG.json)을 읽고 실제 코드·Git 상태를 확인한다. 과거 배포 결과를 현재 원격 상태로 단정하지 않는다.

## 프로젝트 원칙

- Windows x64, .NET 10, Win32/GDI+ 기반 Native AOT 앱이다. UI·직렬화 변경은 AOT 배포에서도 동작해야 한다.
- 한국어로 소통한다. 사용자용 변경 내역은 짧게 쓰며 내부 구현·배포 로그를 섞지 않는다.
- 사용자 설정·캡처 기록과 기존 작업을 보존한다. 요청 범위 밖 변경이나 임의의 커밋·푸시는 하지 않는다.
- 새 캡처가 편집 창을 누적하지 않게 하고 사용자가 정한 창 위치를 유지한다.
- 업데이트를 위해 작업 창을 강제로 닫거나 앱을 강제 종료하지 않는다.
- 인증 토큰·API 키·실제 피드백 내용·이메일을 코드나 문서에 넣지 않는다.

## 구현 규칙

- 주석 변경은 Draw뿐 아니라 HitTest/Bounds, Clone/Offset, Undo/Redo, 저장·복원, 객체 복사·붙여넣기, 그룹 변환까지 확인한다.
- `Editor/AnnotationJson.cs`의 DTO와 JSON 소스 생성기를 유지한다. 새 필드는 이전 기록을 위한 기본값·nullable 호환성을 정한다.
- 객체 선택 V와 이미지 영역 선택 E를 구분한다. 그리기 도구의 빈 곳 드래그를 객체 선택으로 바꾸지 않는다.
- 그룹 크기 조절은 시작 스냅샷에서 매번 계산하며 전체 비율과 겹침 순서를 유지한다. 글자·번호·선·말풍선 꼬리·강조 장식을 같이 조절한다. 드래그 한 번은 Undo 한 번이다.
- `DetailScale`은 둥근 모서리·배지 여백·강조 테두리 등 장식의 배율이다. 저장과 클립보드 전송에서도 보존한다.
- 바깥 가림은 예외 영역을 모아 `Composer`에서 한 번 합성한다. 예외 영역을 여러 번 그릴 수 있게 유지하고, 편집·저장·복사의 결과를 같은 합성 경로로 확인한다.
- 기록 삭제는 확인 후 진행한다. 기록 원본·주석 JSON·썸네일만 지우고 별도 저장 파일은 유지한다.
- 자동 업데이트 ZIP 루트의 앱·글꼴 라이선스·독립 도우미와 기존 시작 확인 신호를 유지한다. 앱과 도우미의 버전은 `publish.ps1`에서 맞춘다. 업데이트 변경 시 전체 Git 이력이 있는 환경에서 배포 빌드 후 `./tools/test-update.ps1 -Version <버전>`으로 구버전 호환과 격리된 교체·복구를 검증한다.
- 피드백 서버 수정은 `serverless/README.md`를 따른다. GitHub 앱 Release와 Sites 서버 배포는 별개다.

## 검증과 사용자 데이터 보호

**`--history-selftest`는 기록을 생성·삭제하고 보관 개수를 바꾼다. 실제 사용자 데이터로 실행하지 않는다.** 모든 앱 selftest 전에 두 환경 변수를 모두 고유한 임시 경로로 지정한다.

```powershell
$testRoot = Join-Path $PWD ('build/selftest-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testRoot | Out-Null
$env:LUNA_SETTINGS_DIR = Join-Path $testRoot 'settings'
$env:LUNA_HISTORY_DIR = Join-Path $testRoot 'history'
```

- 주석·기록·클립보드는 history, 업데이트는 update, 피드백은 feedback selftest를 사용한다. 배포 실행 파일에서도 검증한다. 실행 명령은 `docs/HANDOFF.md`에 있다.
- 수동 UI 확인은 사용자 작업을 보존한다. 실행 파일이 잠겨도 앱을 임의로 강제 종료하지 않는다.
- 문서만 변경하면 앱 버전·실행 파일을 불필요하게 갱신하지 않는다. 링크·기재한 경로·버전 정합성을 확인한다.

## 버전과 문서 갱신 — 매 버전 필수

버전을 올릴 때 아래 항목을 **같은 변경 묶음**에서 갱신한다. 문서 갱신은 버전 작업의 완료 조건이다.

1. `src/LunaCapture/LunaCapture.csproj`의 Version과 `CHANGELOG.json`의 버전·날짜·짧은 사용자용 변경 내역.
2. `docs/HANDOFF.md`의 기준 버전·갱신일, 최근 기능, 소스 위치·검증·제약. 동작이 바뀌면 기존 설명도 수정한다.
3. 조작·단축키·설치·운영 변경 시 `README.md`, `tools/사용법.txt`, `serverless/README.md` 중 관련 문서. 구조·작업 규칙 변경 시 이 `AGENTS.md`도 수정한다.
4. `./publish.ps1`로 루트 EXE·dist·버전별 배포 폴더/ZIP을 갱신하고 배포 실행 파일을 검증한다. 실행 중이라 갱신할 수 없는 산출물은 보고한다.
5. 커밋·푸시 요청 시 문서를 함께 포함한다. main의 버전 변경 푸시 후 Release 워크플로의 빌드·테스트·게시 완료와 최신 Release 자산을 확인한다. 게시한 버전을 덮어쓰지 않는다.

확인한 사실과 남은 제약을 구분하고, 실행하지 않은 검증·배포를 완료로 기록하지 않는다. 문서 갱신만으로 새 버전을 만들 필요는 없다.
