# LunaCapture 인수인계

- 문서 갱신일: 2026-12-17 (한국 시간)
- 코드 기준 버전: **1.2.33** (`src/LunaCapture/LunaCapture.csproj`)
- 1.2.15 공개 릴리스는 1.2.10 이후의 변경 사항을 모은다. 1.2.11~1.2.14의 작업 이력은 아래에 유지하고, 사용자용 CHANGELOG는 1.2.15 한 항목으로 통합했다.
- 저장소: <https://github.com/Yeohyundong/LunaCapture> / 기본 브랜치 `main`
- 시작할 때 Git 상태·현재 버전·요청 범위를 다시 확인한다. 아래 배포 결과는 이전 작업에서 확인한 사실이며 실시간 원격 조회 결과가 아니다.

## 먼저 볼 문서

| 문서 | 용도 |
| --- | --- |
| [AGENTS.md](../AGENTS.md) | 작업 규칙·데이터 보호·매 버전 문서 갱신 의무 |
| [README.md](../README.md) | 앱 개요·설치·업데이트·개발·자동 배포 |
| [사용법](../tools/사용법.txt) | 사용자 조작·단축키 |
| [CHANGELOG.json](../CHANGELOG.json) | 과거부터 현재까지 확인 가능한 버전별 변경 사항 |
| [서버 안내](../serverless/README.md) | 피드백 접수·관리자·서버 수정과 재배포 |

## 앱 구조와 소스 지도

Windows x64 화면 캡처·주석 편집·GIF/MP4 녹화 앱이다. .NET 10 C#, Win32 메시지 루프, GDI/GDI+를 사용하며 Native AOT 단일 EXE로 배포한다. WinForms/WPF 앱이 아니다. UI 글꼴은 실행 파일에 포함되고 배포 시 라이선스를 동봉한다.

`Program.cs`가 진입점이며 `TrayApp` partial들이 트레이·편집·녹화 창 수명을 관리한다. 이미지 데이터는 `PixelImage`, 편집 단위는 `EditorDocument`(원본·주석·HistoryId·제안 파일명·저장 콜백)다. 편집 창은 문서를 바꿔 기록 사이를 이동한다. 새 캡처 때 창을 쌓지 않고 사용자 지정 위치·크기를 복원한다.

아래 경로는 `src/LunaCapture/` 기준이다.

| 영역 | 주요 소스 |
| --- | --- |
| 진입·트레이·창 관리 | `Program.cs`, `TrayApp.cs`, `TrayApp.History.cs`, `TrayApp.PrintScreen.cs` |
| 캡처·파일명 | `Capture/RegionOverlay.cs`, `Capture/CaptureFileName.cs`, `Editor/SettingsWindow.cs` |
| 편집 이벤트·렌더링·도구 | `Editor/EditorWindow.cs`, `Editor/Toolbar.cs` |
| 도형 툴바·불투명도 미리보기·순서 버튼 | `Editor/Toolbar.Shapes.cs`, `Editor/EditorWindow.ShapeControls.cs` |
| 도형 모양·색상·전체 크기 | `Editor/EditorWindow.Shapes.cs`, `Editor/Annotations.cs`, `Editor/ColorPaletteSections.cs` |
| 파일 열기·편집본 저장 | `TrayApp.History.cs`, `TrayApp.cs`, `Editor/EditorDocument.cs`, `Editor/EditorWindow.Images.cs`, `Services/EditableImageFile.cs` |
| 투명 이미지·PNG 저장 | `Graphics/PixelImage.cs`, `Graphics/GdiSurface.cs`, `Graphics/PngEncoder.cs`, `Interop/GdiPlus.cs`, `Editor/Composer.cs`, `Editor/TransparencySelfTest.cs` |
| 이미지 추가·배치·파일 드롭 | `Editor/EditorWindow.Images.cs`, `Editor/ImagePlacement.cs`, `Editor/ImageInsertionSelfTest.cs`, `Services/FileDialog.cs`, `Services/ClipboardService.cs` |
| 이미지 영역 선택·자르기 | `Editor/EditorWindow.Region.cs` |
| 객체 선택·이동·전송·크기 조절 | `Editor/EditorWindow.Objects.cs`, `Editor/ObjectTransfer.cs`, `Editor/ObjectScale.cs` |
| 연결선·도형 접점 | `Editor/ArrowAnnotation.cs`, `Editor/Connectors.cs`, `Editor/EditorWindow.Lines.cs`, `Editor/ConnectorSelfTest.cs` |
| 주석 모델·그리기·직렬화 | `Editor/Annotations.cs`, `Editor/Stickers.cs`, `Editor/AnnotationJson.cs`, `Editor/Composer.cs` |
| 색상 | `Editor/EditorWindow.Palettes.cs`, `Editor/ColorPaletteWindow.cs`, `Editor/ColorPaletteSections.cs`, `Editor/ScreenColorPicker.cs` |
| 기록 | `Services/HistoryStore.cs`, `Editor/HistoryPanel.cs`, `Editor/HistoryWindow.cs`, `Editor/HistoryDeleteButton.cs` |
| 도형 꼬리·편집 화면 배율 | `Editor/ShapeTail.cs`, `Editor/EditorWindow.Shapes.cs`, `Editor/EditorWindow.Zoom.cs` |
| 모자이크·블러·딤드·네온 강조선 | `Editor/EditorWindow.Masks.cs`, `Editor/Annotations.cs`, `Editor/BlurFilter.cs`, `Editor/MaskGlow.cs`, `Editor/Composer.cs` |
| 설정 | `Services/AppSettings.cs`, `Editor/SettingsWindow.cs`, `TrayApp.Settings.cs`, `Editor/EditorWindow.Settings.cs` |
| GIF·동영상 | `TrayApp.Recording.cs`, `Recording/`, `Gif/`, `Editor/GifTrimWindow.cs` |
| 클립보드 | `Services/ClipboardService.cs` |
| 설치·업데이트 | `Services/Installer.cs`, `Services/UpdateService.cs`, `Services/UpdateInstaller.cs`, `Services/ReleaseChannel.cs`, `TrayApp.Updates.cs`, `Editor/UpdateFailureWindow.cs`, `src/LunaCapture.Maintenance/` |
| 업데이트 내역 | `Services/ReleaseNotes.cs`, `Editor/UpdateNotesWindow.cs`, 루트 `CHANGELOG.json` |
| 앱 내 피드백 | `Editor/FeedbackWindow.cs`, `Services/FeedbackClient.cs`, `Services/ReleaseChannel.cs` |
| 네이티브 API·메모리·그림 | `Interop/`, `Graphics/` |

## 현재 기능과 보존할 UX

- PrtSc 캡처, 캡처 화면 Tab 녹화 모드, Shift+PrtSc 기록 창. 편집 도구 모음에 저장 폴더 열기가 있다.
- 선(A)은 직선·L자형·곡선과 양끝 장식을 고른다. 도형의 상하좌우 접점에서 끌어 연결한다. 선 더블클릭으로 옵션 변경, 양끝 손잡이로 재연결, 몸통 이동으로 분리한다. L자형 선의 노란 마름모를 끌면 양 끝은 고정되고 꺾이는 위치만 바뀐다.
- 편집 창의 파일 열기(Ctrl+O)나 트레이의 이미지 파일 열기로 새 문서를 연다. 기존 작업은 저장 후 같은 창에서 전환한다.
- 투명 PNG를 열면 체크무늬로 미리 보며 자동 저장·선택 저장·기록 복원에 알파가 유지된다. 투명 이미지의 오려내기는 빈 자리를 투명하게 지운다.
- 상단 그림 삽입(Ctrl+I), 탐색기 파일 드롭, Ctrl+V로 현재 이미지 위에 그림을 추가한다. E로 영역을 먼저 지정하면 그 안에 비율을 유지해 맞춘다.
- 도형(R)은 기본 사각형·둥근 사각형·타원과 테두리·채우기별 색상 및 불투명도를 제공한다. R 메뉴에서 꼬리를 추가하고 B로 켜고 끈다. 텍스트·도형 안 글자·말풍선·번호의 폰트 크기를 조절한다.
- 마우스 휠이나 상단 − / +로 편집 화면 배율을 바꾼다. 휠 버튼으로 화면 이동, 배율 숫자나 Ctrl+0으로 창에 맞춘다. M에서 모자이크·블러·딤드와 안쪽·바깥쪽을 고른다.
- 도형을 그리거나 하나 선택하면 상단에 채우기와 테두리 조절 행이 나타난다. 다른 도구는 단일 색상 버튼을 쓴다. 팝업은 My color·추천 컬러·기본 팔레트로 나뉜다. HEX/RGBA·색조·투명도·스포이드 상세 설정, 맞춤 색상 최근 24개, 추천 무드 9가지(각 6색), 마지막 설정 저장을 지원한다. 추천 RGB를 공식 PANTONE 측색값으로 간주하지 않는다.
- 번호는 테두리 없는 원·사각형·광택 사각형이다. 광택 선의 바깥→안쪽 순서는 **그림자→흰색→선택 색상**이다.
- 번호 클릭은 배지, 드래그는 영역 박스다. 시작 꼭짓점 주변 4사분면을 고르면 드래그 방향에 따라 반전한다. 폰트에 맞춰 여러 자리 배지 크기를 계산하고 마지막 설정을 기억한다.
- 배지를 직접 드래그해 박스와 독립된 위치로 옮기며 수동 위치를 저장한다. 박스는 네 모서리로 조절한다. 배지 더블클릭은 팝업 없이 내부 입력, Enter 확정·Esc 취소다. 중복 번호를 허용하고 다음 번호는 현재 이미지의 유효한 최대 번호+1이다. 삭제 후 오래된 증가 카운터를 사용하지 않는다.
- 보조 메뉴는 옵션 선택·이미지 클릭·도구 버튼·Esc로 접힌다. 이미지 위를 계속 가리는 동작을 다시 도입하지 않는다.
- 파일명은 앱 이름 우선 / 날짜·시간 우선 / Luna 고정 3가지다. 타임스탬프는 `yyyyMMdd_HHmmss_fff`, 전체 화면·앱 판별 실패는 Luna 대체. 금지 문자 치환과 앱 이름 길이 제한을 적용한다.

## 최근 변경 사항

### 1.2.33 — 투명 PNG 편집 및 저장

- 파일은 직선 알파 BGRA로 읽는다. 투명 픽셀이 있으면 `GdiSurface.PreserveAlpha`를 켜고 `Gfx.ForSurface`에서 ARGB 비트맵으로 그린다. 캡처 DC의 예약 바이트는 불투명으로 처리한다. `Composer.DrawPreview`는 편집 뒷면 버퍼와 기록 썸네일에만 체크무늬를 그린다.
- 그림 삽입은 배경 알파까지 반영해 합성한다. 모자이크·블러는 알파로 색을 가중하고 딤드와 함께 기존 알파를 유지한다. 투명한 오려내기 자리는 기존 PatchAnnotation의 Color 0으로 기록한다. 기존 불투명 패치는 주변색을 유지한다.
- `PngEncoder.Write`는 투명 픽셀이 있으면 RGBA, 없으면 RGB로 저장한다. 편집본·다른 이름으로 저장·선택 영역·기록 원본에 공통 적용된다. 이미 흰색으로 합성된 구버전 편집본의 투명도는 복구할 수 없어 원본 PNG를 다시 열어야 한다.
- 로컬 1.2.33 Native AOT에서 history·update·feedback·gif·recording 검사 통과. 투명도 256단계, 반투명 그림과 도형의 겹침, 글자·가림 효과·오려내기, PNG 저장·기록 복원과 기존 주석 30개 재합성(차이 0바이트)을 확인했다. 숨긴 편집 창에서 체크무늬 분리, 확대·축소, 자르기와 실행 취소·다시 실행, 같은 크기의 불투명 문서로 전환을 검사했다. 파일 선택 결과는 모의 입력했다.
- `tools/test-update.ps1 -Version 1.2.33`에서 구버전 호환과 격리된 취소·복구·교체를 확인했다. 루트·dist·빌드·배포 폴더·ZIP의 앱 해시와 ZIP 내 7개 파일이 배포 폴더와 일치했다.

### 1.2.32 — 이미지 파일로 새 편집 시작

- 편집 창의 파일 열기(Ctrl+O)는 기록 앞에, 그림 삽입(Ctrl+I)은 스티커 옆에 둔다. 좁은 창은 삽입으로 줄인다. 마우스 안내와 파일 선택 창 제목도 구분한다. 트레이의 이미지 파일 열기는 편집 창이나 캡처 기록 유무와 관계없이 파일을 고른다.
- 파일 한 장을 읽은 뒤에만 현재 문서의 수정 내용을 저장한다. 선택 취소·읽기 실패·기존 문서 저장 실패 시 문서 전환을 중단한다. 성공 시 창 위치·크기는 유지하고 주석·선택·실행 취소·수동 배율을 초기화한다. 제목에 파일명·크기·원본 유지를 표시한다.
- PNG·JPEG·BMP·GIF 첫 장을 원본 크기로 연다. 디코딩한 BGRA 기준 128 MiB까지이며 1.2.32에서는 투명 픽셀을 흰색 위에 합성했다. 1.2.33부터 파일 열기도 투명도를 유지한다. 그림 삽입은 알파를 그대로 쓴다.
- 직접 연 파일의 최초 자동 저장은 이미지 저장 폴더에 `파일명_편집본.png`를 새로 만들고 동명이면 (2)부터 번호를 붙인다. 원본 경로는 자동 저장에 사용하지 않는다. 기록이 켜져 있으면 이때부터 편집본과 주석을 보관한다. 열기만 하거나 전부 되돌리면 자동 저장하지 않는다. Ctrl+S는 기존 다른 이름으로 저장이다.
- 로컬 1.2.32 Native AOT에서 history·update·feedback·gif·recording 통과. 파일 열기·삽입의 투명도 차이, 원본·동명 편집본 보존, 100~200% 화면 배율에서 툴바 배치와 클릭 판정을 검사했다. 격리된 편집 창에서 파일 선택 결과를 모의 입력해 선택 취소, 같은 창에서 새 문서로 전환, 삽입 후 실행 취소, 수정한 문서 저장 콜백을 확인했다. Windows 파일 선택 창과 트레이 메뉴의 실제 마우스 조작은 미검증이다.
- `tools/test-update.ps1 -Version 1.2.32`에서 구버전 호환과 격리된 취소·복구·교체를 확인했다. 루트·dist·빌드·배포 폴더·ZIP의 앱 해시와 ZIP 내 7개 파일이 배포 폴더와 일치했다.

### 1.2.31 — 이미지 파일 추가와 크기 맞춤

- 편집 창의 이미지 버튼·Ctrl+I·우클릭·E 영역 메뉴는 다중 선택 파일 창을 연다. 탐색기 드롭(WM_DROPFILES)과 파일 복사(CF_HDROP)도 같은 경로로 처리한다. 트레이에서 문서를 여는 동작은 그대로다.
- 파일 한 장은 드롭 지점 또는 중앙에 놓고 캔버스 안으로 보정한다. 큰 그림만 줄인다. E 영역을 지정하면 드롭 위치보다 영역을 우선하고 작은 그림도 확대한다. 여러 파일은 격자로 놓고 한 번에 되돌린다. 추가한 그림은 V로 선택되며 우클릭으로 캔버스 맞춤·원본 크기를 바꾼다. 원본 크기는 캔버스를 넘을 수 있다.
- PNG·JPEG·BMP·GIF 첫 프레임을 지원한다. 한 번에 읽을 원본 BGRA 합계는 128 MiB까지이며 읽지 못한 파일 수를 알린다. 파일을 닫은 뒤에도 기존 ImageAnnotation에 원본 픽셀을 유지하고 표시 좌표만 변경한다. 투명 경계는 알파 가중 보간한다. 기존 JSON 형식을 유지한다.
- 숨겨진 편집 창에서 합성한 파일 드롭 메시지로 가장자리·확대 상태·E 영역·다중 배치와 실행 취소·다시 실행을 검사했다. 실제 탐색기 마우스 조작과 파일 대화상자 선택, 사용자 클립보드 교체는 진행하지 않았다.
- 로컬 1.2.31 Native AOT에서 history·update·feedback·gif·recording 검사를 통과했다. 주석 30개 저장·복원 후 합성 결과 차이는 0바이트였다. `tools/test-update.ps1 -Version 1.2.31`에서 구버전(1.2.2·1.2.21) 호환과 격리된 취소·복구·교체를 확인했다. 루트·dist·빌드·배포 폴더·ZIP 실행 파일 해시와 ZIP의 7개 파일이 배포 폴더와 일치했다.

### 1.2.30 — 도형 꼬리·화면 확대·딤드

- 별도 말풍선 도구를 없앴다. 사각형·둥근 사각형·타원에 R 메뉴의 꼬리 여섯 방향이나 없음을 적용한다. B는 마지막으로 선택한 방향을 켜거나 끈다. 새 문서의 기본값은 꼬리가 없는 테두리 사각형이다. R로 덧그릴 때는 손잡이 외의 기존 도형을 이동하지 않는다. 몸통 더블클릭으로 글자를 입력한다.
- 새 도형의 `RectAnnotation.Tail`은 선택적 값 형식이다. `AnnotationJson.cs`의 기존 꼬리 필드에 부착 방향, 상대 위치, 폭, 이미지 좌표 끝점을 저장한다. 필드가 없으면 꼬리 없는 도형이다. 예전 `bubble` 기록은 글자에 맞춰 몸통을 배치하던 방식을 유지하며 R로 꼬리를 바꾼다. 그룹 변환은 끝점과 폭도 변환한다. 도형 손잡이 0~3은 몸통, 4~6은 시작·끝·폭이다. 이전 말풍선은 0~2가 꼬리다.
- 휠은 포인터 위치를 기준으로, 버튼과 Ctrl+−/Ctrl++는 화면 가운데를 기준으로 최대 1600%까지 확대한다. 휠 버튼 드래그로 이동한다. 보기만 바꾸므로 저장·복사 픽셀과 실행 취소 기록은 그대로다. 문서 전환이나 자르기로 원본이 바뀌면 자동 맞춤으로 돌아간다.
- `MosaicMode`는 기존 0~3을 유지하며 4·5는 안쪽·바깥쪽 딤드다. 어둡기는 0~100%, 기본 50%다. 블록 크기·블러 반경과 분리해 저장한다. 딤드는 밝기를 낮추는 효과라 글자가 남을 수 있다. 바깥 딤드는 `Composer`에서 한 번만 적용하고 예외를 모두 복원한다.
- 숨김 편집 창에서 채워진 도형 위에 덧그리기, 더블클릭 입력, 손잡이 세 개, 몸통 크기 조절, 취소·실행 취소·다시 실행, 이전 말풍선 편집, 포인터 중심 확대와 화면 이동, 원본 픽셀 보존, 두 예외 영역에 딤드 적용, 세 방식 전환, 100~200% 화면 배율에서 작은 도형의 손잡이와 메뉴 판정을 확인했다. 실제 마우스 대신 편집기 이벤트를 호출했다.
- 로컬 1.2.30 Native AOT 실행 파일에서 history·update·feedback·gif·recording 검사를 통과했다. 꼬리 도형과 딤드가 포함된 주석 30개를 재합성해 원본과 비교한 결과 차이는 0바이트였다. `tools/test-update.ps1 -Version 1.2.30`에서 구버전 호환과 격리된 취소·복구·교체를 확인했다. 루트·dist·배포 폴더·ZIP의 실행 파일 해시가 일치했다.

### 1.2.29 — 도형 선택 툴바와 순서 버튼

- R로 그릴 때는 새 도형 기본값을, 도형을 하나 선택하면 해당 도형의 채우기와 테두리를 표시한다. 색상·불투명도는 독립적으로 조절한다. R 메뉴에는 모양 세 가지·기본 사각형·전체 크기만 남겼다. R·V에서 빈 도형 안쪽도 짧게 클릭하면 선택한다. 다른 객체가 맞으면 해당 객체를 우선한다.
- 슬라이더와 없음·30%·60%·100%는 불투명도 기준이다. 드래그 중에는 원래 순서에 복제본을 합성한다. 놓으면 한 번만 실행 취소 기록을 남기고 Esc·캡처 해제 시 취소한다. 실행 취소·다시 실행 시 같은 `ShapeId`가 있으면 선택을 유지한다.
- 객체가 두 개 이상이고 도형 하나를 선택하면 도형 근처에 순서 버튼 네 개를 그린다. 위쪽 공간이 부족하면 아래나 안쪽으로 옮긴다. 드래그·옵션 메뉴 표시 중에는 숨긴다. 저장·복사에는 버튼을 포함하지 않는다.
- 숨김 편집 창에서 R·V 선택, 양쪽 불투명도, 미리보기와 확정 결과 일치, 실행 취소·다시 실행과 Esc, 순서 네 방향, 전체 크기 및 100~200% 배율의 좁은 창 배치를 검사했다. 마우스 동작은 편집기 이벤트를 호출해 검증했다.
- 1.2.29 로컬 Native AOT 실행 파일에서 history·update·feedback·gif·recording 자체 검사를 통과했다. 주석 28개를 복원해 다시 합성한 결과가 원래 결과와 바이트 단위로 일치했다. `tools/test-update.ps1 -Version 1.2.29`의 구버전 호환·격리 취소·복구·교체 검사와 루트·dist·배포 폴더·ZIP 실행 파일의 해시 비교도 통과했다.

### 1.2.28 — 도형 편집과 연결선

- 새 문서는 테두리 사각형으로 시작한다. 기존 설정의 `ShapeStyle` 값은 보존하되 새 문서에 적용하지 않는다. 선택한 도형과 새로 그릴 도형의 설정을 분리한다. 이 버전의 R 메뉴에 있던 색상·불투명도는 1.2.29에서 상단 툴바로 옮겼다. 둘 다 없음으로 바꾸면 반대쪽을 켠다. 테두리를 끄면 채우기 30%, 채우기를 끄면 테두리 100%다.
- `RectAnnotation`과 `AnnotationDto`의 `FillColor`가 null이면 기존 단색·채움 모드로 복원한다. 새 도형의 `Color`는 테두리, `FillColor`는 내부 ARGB다. 새 테두리는 박스 안쪽에 그리며 이미지 바깥에서 시작·종료한 좌표는 이미지 경계로 제한한다. 전체 크기 버튼은 선택한 도형이 있으면 그 도형을 사각형으로 맞추고, 없으면 새로 만든다.
- R에서는 손잡이 외의 드래그가 새 도형을 만들고 클릭은 선택한다. V는 이동, E는 이미지 영역 선택이다. R·V에서 Alt+클릭으로 겹친 객체를 순환한다. `EditorWindow.Objects.cs`에서 우클릭 메뉴를 공유한다. 앞뒤 이동은 다중 선택 내부 순서를 유지한다. 글자 재편집을 마치면 원래 순서로 되돌린다.
- 숨김 편집 창에서 도형 메뉴 19개 항목의 좌표(100·125·150·200%), 여백 드래그·축소 화면 역방향 드래그, 전체 이미지 사각형 생성·맞춤, 테두리 없는 반투명 채우기, 겹쳐 그리기, 아래 객체 선택·이동, 네 가지 순서 변경·Undo/Redo, 글자 재편집·그룹 순서 유지를 확인했다. 실제 Alt 키 입력과 운영체제의 우클릭 팝업 선택은 수동 검증하지 않았다.

- `EditorWindow.Lines.cs`가 메뉴, 표시 배율 기준 12px 안의 가까운 연결점 선택과 끝점 편집을 담당한다. 저장한 선 설정은 `AppSettings.LineRoute/LineStart/LineEnd`다. 직선·일반 시작·끝 화살표가 초기값이다. 접점 표시는 캔버스에만 그린다.
- `ArrowAnnotation`은 기존 `arrow` 형식에 경로와 양끝 모양 및 선택적 연결 정보를 추가했다. `RectAnnotation.ShapeId`는 기존 기록에서 새로 만든다. 도형의 텍스트를 편집하는 동안에도 임시로 빠진 도형을 찾아 연결을 유지한다. `Attachment.Refresh`가 이동·크기 변경·Undo/Redo 후 좌표를 갱신한다. 복사본의 도형 ID는 붙여넣기마다 재발급한다. 대상이 없으면 연결 방향만 남겨 선 모양을 유지한다.
- 직각선은 접점 방향에 맞추어 여러 번 꺾일 수 있다. 곡선은 3차 베지어로 계산한다. 연결 대상은 사각형·둥근 사각형·타원이다. 다른 객체를 피해 가는 자동 경로 탐색은 지원하지 않는다.
- `ArrowAnnotation.Handles`의 0·1은 양 끝, 2부터는 중간 구간이다. `EditorWindow`가 드래그 시작 시점의 복제본을 기준으로 세로 구간은 좌우, 가로 구간은 상하로 움직인다. 단일 모서리는 두 축을 함께 조정한다. 마주 보는 접점이 일직선일 때는 가운데를 끌어 우회시킨다.
- `AnnotationDto.Bends`가 없는 기존 기록은 자동 경로다. 수동 조정 후에는 `ElbowBends`에 양 끝의 중점 기준 변위를 저장하고 `ObjectScale.Apply`에서 함께 확대·축소한다. 끝점을 다른 방향의 접점으로 다시 연결하면 자동 경로로 돌아간다.
- `--history-selftest`의 `ConnectorSelfTest`가 선 48종, 구버전 화살표, 꺾임 조정, 이동·크기 조절·복사·삭제·기록 왕복을 검사한다.

- 1.2.28 로컬 Native AOT 배포본으로 history/update/feedback/gif/recording 자체 검사를 통과했다. `tools/test-update.ps1 -Version 1.2.28`에서 1.2.2·1.2.21 ZIP 호환 및 격리된 취소·복구·교체를 확인했다. 루트·dist·배포 EXE와 ZIP 내부 파일의 해시 일치를 확인했다.
- 같은 소스로 만든 별도 숨김 편집 창에서 메뉴 클릭과 손잡이 판정(100·125·150·200%), 연결선 생성, 도형 이동·리사이즈, 마름모 드래그 중 접점 고정, 한 번의 Undo/Redo, Esc 취소, 선 더블클릭, 끝점 재연결·분리를 검사했다. 실제 사용자 설치본 변경이나 GitHub 게시를 진행하지 않았다.
- 이 PC에서는 .NET SDK 10.0.405와 SDK에 대응하는 ILLink 작업 DLL(10.0.16)을 사용했다. MSB4216으로 별도 작업 호스트 연결이 실패해 로컬 임시 `CustomAfterMicrosoftCommonTargets`로 `ComputeManagedAssemblies`만 같은 프로세스에서 실행했다. 배포 스크립트와 CI 설정은 그대로다.

### 1.2.27 — 저장 폴더 변경 시 응답 없음 수정

- `Program.cs`의 UI 진입점은 `[STAThread]`로 유지한다. 1.2.26과 같은 Native AOT 시험판에서 MTA로 시작하면 `CoInitializeEx`가 `RPC_E_CHANGED_MODE`(0x80010106)를 반환하고 폴더 창 표시가 멈췄다. 녹화 자체 검사는 실제 MP4 인코더와 같이 별도 MTA에서 실행한다.
- `Services/FolderPicker.cs`에서 COM 초기화와 결과를 확인하고 해제한다. `Editor/SettingsWindow.cs`는 취소와 선택 실패를 구분하며 기존 경로를 유지한다. `Services/AppSettings.cs`는 설정 교체 시 일시적 접근 거부·공유 위반에 한해 최대 70ms 대기하며 재시도한다.
- `--history-selftest`에 UI 스레드 모드와 이미지·GIF / 동영상 경로 분리 복원 검사를 추가했다. 실제 폴더 창 표시와 선택·취소는 대화형 Windows 환경에서 별도 확인한다.
- `Editor/EditorWindow.cs`의 `StripRect`는 낮은 창에서 메뉴 위 여백부터 줄인다. 1.2.27 배포 EXE 자체 검사 5종과 구버전 ZIP·복구 검사를 통과했다. 실제 Windows 폴더 창 시험, 이모지 메뉴 검증과 남은 제약은 [로컬 QA 결과](QA-1.2.27.md)에 정리했다.

### 1.2.26 — 한글 자간과 설정 화면 정렬

- `tools/make_ui_font.py`의 `balance_ui_spacing`이 Medium용 완성형 한글의 오른쪽 여백 편차를 줄이고 단어 사이를 소폭 넓힌다. 원본 Pretendard Medium TTF로 재생성한다. 이미 보정한 파일을 다시 입력하지 않는다. 폰트 파일의 폭을 바꾸므로 GDI+ 측정과 그리기에 동일하게 반영된다. Regular·Bold와 주석용 맑은 고딕은 유지한다.
- `Interop/Icons.cs`의 `Icons.Label`에서 실제 문구 너비로 툴바·설정·녹화 버튼의 아이콘과 글자를 정렬한다. `Editor/Toolbar.cs`는 남은 너비 안에서 버튼 간격을 배분한다. `Editor/SettingsWindow.cs`는 행 중심을 기준으로 제목·설명을 배치하고 단축키 두 개가 한 줄에 안 들어가면 두 줄로 나눈다.
- 로컬 1.2.26 Native AOT의 GIF·기록·업데이트·피드백·녹화 및 구버전 ZIP 호환·교체·복구 검사를 통과했다. 이전 Medium과 글자 윤곽·문자 매핑이 동일함을 확인했다. 별도 화면 검사에서 100~200% 배율과 긴 단축키 표시를 확인했다. 임시 설정을 연속 저장할 때 `AppSettings.TrySave`의 파일 교체에서 접근 거부가 한 번 발생했다. 입력 간격 160ms로 다시 실행해 저장·복원을 확인했으며 저장 코드는 변경하지 않았다.

### 1.2.25 — 편집 툴바와 설정 창

- 편집 창과 트레이의 설정 진입점은 `TrayApp.Settings.cs`에서 하나의 `Editor/SettingsWindow.cs`로 연결한다. 트레이 최상위 메뉴는 Windows 메뉴를 유지한다. 파일 이름은 기존 `CaptureNameStyle`과 `CaptureFileName.Create`를 사용한다. 보관 수 축소 시 확인 후에만 저장·정리하며 열려 있는 기록 목록과 편집기 패널을 갱신한다.
- 캡처·녹화 / 저장·기록 / 시스템 탭과 공통 업데이트·피드백 버튼이 있다. 좌우로 탭을 바꾸고 Tab·Shift+Tab, Enter·Space, Esc를 지원한다. 설정 창이 열려 있는 동안 기존 업데이트 대기 조건을 유지한다. 단축키·업데이트·피드백으로 이동할 때 설정 창을 먼저 닫는다.
- `Editor/Toolbar.cs`의 오른쪽 버튼은 16px Medium이다. 너비에 따라 아이콘을 생략하거나 두 줄로 배치한다. `Interop/GdiPlus.cs`에서 UI의 글자 표시만 바꾸며 이미지 합성은 기존 방식이다. `Fonts/LunaSans-Medium.ttf`는 Pretendard v1.3.9 Medium을 기존 방식으로 축소했다. `tools/make_ui_font.py`의 선택 인자에 Medium TTF를 전달하면 다시 만든다.
- 로컬 렌더링 검사에서 100~200% 배율의 툴바 버튼, 설정 탭과 키보드 이동, 임시 설정 저장·복원을 확인했다. 설치 제거, Windows 시작 등록, 실제 사용자 기록 축소와 다중 모니터 간 이동은 실행하지 않았다.
- 로컬 Native AOT 1.2.25에서 GIF·기록·업데이트·피드백·녹화 검사와 1.2.2·1.2.21 ZIP 호환, 교체·취소·복구 검사를 통과했다. 툴바 버튼 범위 검사는 `--history-selftest`에 포함된다. 개발용 `--preview-editor`에서는 트레이 연결이 없어 설정을 열 수 없다.

### 1.2.24 — 이모지와 최근 스티커

- 편집 창의 웃는 얼굴 또는 `S`로 연다. `Editor/EditorWindow.Emoji.cs`가 9열 선택 창, 탭, 휠·스크롤바, 미리보기와 교체를 처리한다. 시계 탭은 `AppSettings.RecentStickers`의 최근 16개, 별 탭은 기존 7개다. 캡처 화면의 `S`는 그대로 영역 저장이다.
- `Editor/EmojiCatalog.cs`에 7개 분류 300종을 정의한다. `StickerAnnotation.Kind`와 설정의 정수는 기존 0~6을 유지하고 새 그림은 단일 유니코드 코드 포인트를 쓴다. 배열 순번을 저장하지 않는다. 여러 코드 포인트로 된 그림은 별도 ID 설계가 필요하다.
- `Emoji/emoji_u*.png`는 Google Noto Emoji v2.051의 128px 원본이다. `Interop/EmbeddedPng.cs`가 필요할 때 읽고 최대 128개를 보관한다. 크게 확대하면 원본 해상도의 한계가 있다. EXE에 PNG와 `NotoEmoji-LICENSE.txt`를 내장하며 선택 창 하단에서 라이선스를 열 수 있다. ZIP에도 전문을 동봉한다.
- `--history-selftest`에 전체 PNG 로딩, 기본 스티커, 최근 설정, 저장·복원, 객체 전송 및 그룹 크기 조절 검사를 포함한다. 로컬 테스트에서 100~200% 배율과 짧은 창에 대해 탭·셀 좌표, 휠·스크롤바 범위, 배치·교체·실행 취소·다시 실행을 확인했다.
- 로컬 Native AOT 1.2.24의 GIF·기록·업데이트·피드백·녹화 검사, 1.2.2·1.2.21의 ZIP 인식과 격리 환경 교체·취소·복구 검사를 통과했다. 배율 검사는 편집기 코드를 별도 테스트에서 호출한 결과이며 실제 다중 모니터 간 이동은 미검증이다.

### 1.2.23 — GIF 크롭 버튼

`Editor/GifTrimWindow.cs`에서 재생 옆 **크롭** 또는 **크롭 변경**을 누르면 재생을 멈추고 한 번만 영역을 지정한다. `Interop/Icons.cs`의 크롭 아이콘과 선택 중 테두리·십자 커서·안내 문구로 상태를 구분한다. 드래그를 마치면 선택이 고정되며 **크롭 해제**로 전체 화면으로 돌아간다. 선택 중 Esc 또는 **선택 취소**는 이전 선택을 유지한다. 버튼은 같은 곳에서 누르고 놓아야 동작하며 크롭 모드에서는 저장을 막는다.

합성 GIF로 숨긴 편집 창에서 기본 드래그 무시, 재생 일시정지, 클릭만 한 경우, 역방향 드래그, 선택 전·도중 취소, 재선택, 크롭 해제, 시간 구간과 함께 저장, 저장 실패 후 재시도와 원본 복원을 확인했다. 로컬 Native AOT 배포본의 GIF·기록·업데이트·피드백·녹화 selftest와 구버전 ZIP 호환 및 교체·복구 검사를 통과했다. 실제 사용자 녹화와 다중 DPI 조작은 미검증이다.

### 1.2.22 — 자동 업데이트 안정화

- 설치본은 시작 시와 이후 4시간 간격으로 확인한다. 확인·다운로드·도우미 준비 실패 시 자동 업데이트가 켜져 있으면 5분 → 30분 → 60분 간격으로 재시도한다. 실행 중인 앱이 교체 후 곧바로 종료되어 복원한 경우에는 반복 재시작 방지를 위해 기존 24시간 보류를 유지한다.
- 트레이와 편집 창 설정 메뉴의 상태 표시를 공유한다. 실패 알림이나 메뉴에서 원인을 보고 다시 시도 또는 복구를 선택한다. 복구는 검증한 새 EXE를 다시 해시 확인한 후 일반 설치 창으로 열고, 사용할 수 없으면 공식 최신 EXE 주소를 브라우저에 연다. 자동 실패는 작업 중 창을 띄우지 않는다.
- 새 ZIP 루트의 `LunaCapture.Maintenance.exe`와 앱은 같은 버전이며 `asInvoker`를 명시한다. ZIP 해시와 두 EXE의 버전을 확인하고 추출 시 해시를 계산한다. 실행 직전에 도우미 해시를 재확인한다. 도우미는 실행 경로, 부모 PID·시작 시각·경로 또는 해시, 설치본과 후보 버전, EXE 해시를 확인하고 교체 전 앱의 자발적 종료를 기다린다. 임시 폴더는 시작 시 7일 넘은 알려진 구성만 정리한다.
- 1.2.21 이하는 현재 실행본을 복사한 기존 도우미로 1.2.22를 설치한다. 구버전의 740 오류로 도우미 실행 자체가 실패하면 최신 EXE로 1회 수동 업데이트가 필요하다. 1.2.22부터 다음 ZIP의 독립 도우미를 사용한다. 기존 도우미가 보내는 `--update-health`와 version/healthy 신호, ZIP 루트의 EXE·라이선스 이름을 유지한다.
- 로컬에서 .NET SDK 10.0.405로 빌드하고 GIF·기록·업데이트·피드백·녹화 selftest를 통과했다. `./tools/test-update.ps1 -Version 1.2.22`는 Git의 1.2.2 및 1.2.21 업데이트 코드로 후보 ZIP을 검증한 뒤 임시 경로에서 도우미의 교체 로직, 취소, 시작 실패에 따른 복구, 교체된 EXE의 selftest 재실행을 검사한다. 실제 사용자 설치본 교체나 실사용 PC의 740 재현은 포함하지 않는다.

### 1.2.21 — GIF 화면 크롭과 반복 편집

`Editor/GifTrimWindow.cs`에서 남길 영역 바깥의 음영과 원본 기준 픽셀 크기를 표시한다. 1.2.23부터는 크롭 버튼을 누른 뒤 드래그한다. 타임라인 구간과 함께 저장할 수 있다. 저장 폴더 버튼은 `TrayApp.Recording.cs`에서 해당 GIF가 있는 폴더를 연다.

`Gif/GifReader.Export.cs`는 녹화 GIF의 프레임별 변경 영역을 잘라 색상표·투명색·표시 시간을 유지한다. 중간부터 자르면 첫 장은 합성 후 다시 양자화한다. 저장은 같은 경로에 덮어쓴다. 첫 교체 전 `GifReader.DetachSource`가 원본을 임시 파일에 복사해 창이 닫힐 때까지 유지하므로 원본 크기만큼 임시 공간이 필요하다. 저장 중에는 재입력과 닫기를 막고 실패 시 편집 상태를 유지한다.

로컬 Native AOT 배포판에서 GIF·기록·업데이트·피드백·녹화 selftest를 통과했다. 격리된 테스트 경로로 `--gif-selftest 샘플.gif`를 실행하면 합성 GIF의 프레임별 픽셀·시간, 구간과 크롭 동시 저장, 원본 복원을 검증한다. 별도 숨김 창 테스트에서 역방향 드래그, 파일 잠금 실패 후 재시도, 폴더 버튼 콜백, 크롭 해제, 구간만 저장, 원본 복원을 확인했다. 실제 탐색기 실행과 다중 DPI 조작은 미검증이다.

### 1.2.20 — 개인 저장 영역

`Capture/RegionOverlay.Saved.cs`에서 사진·녹화 공용 저장 영역을 만든다. S로 새 영역을 지정하고, 저장한 영역을 선택한 상태에서 S를 누르면 수정·삭제 패널이 열린다. 일반 드래그는 기존대로 즉시 캡처한다. 미리보기에서 드래그·방향키는 위치만 바꾸고, 다시 저장해야 다음에도 반영된다. Enter 또는 상단 확인 버튼이 기존 캡처·녹화 경로를 사용한다.

`Capture/RegionSavePanel.cs`가 이름·크기·창 기준 위치를 설정한다. `AppSettings.SavedRegions`는 기본 빈 목록이다. `Capture/SavedRegion.cs`는 가상 화면의 실제 픽셀 좌표와 선택한 앱의 창 왼쪽 위로부터의 거리를 저장한다. 해당 앱에서 영역 크기를 수용하는 앞쪽 창을 우선하고, 찾지 못하면 화면 좌표로 복원한다. 브라우저 탭·Unity 패널 내부의 배치 변화는 사용자가 미리보기에서 맞춘다. 모니터 구성이 달라지면 같은 크기로 위치를 보정하며 화면보다 큰 영역은 수정 여부를 묻는다.

1.2.20 로컬 Native AOT 실행 파일에서 기록·업데이트·피드백·녹화 selftest를 통과했다. 기록 테스트에 저장 영역 왕복과 가상 화면 좌표 검증을 추가했다. 별도 테스트에서 한글 이름 입력, 640×360 지정, 임시 이동, 사진 자르기·녹화 범위 전달, 삭제 후 재로드와 일반 드래그를 확인했다. 실제 Chrome과 Unity 창의 배치별 동작은 미검증이다.

### 1.2.19 — MP4 높음 화질과 트레이 편집 창 복원

`Recording/VideoPlanner.cs`의 높음 기준을 픽셀·프레임당 0.12에서 0.24비트로 올렸다. 1344×766·60fps의 목표 영상 비트레이트는 약 7.4Mbps에서 14.8Mbps로 올라간다. 기존 80Mbps 상한을 적용하며 보통·낮음은 기존 배율을 쓴다. 목표 용량을 설정하면 `RecordSetupWindow`가 용량과 길이로 비트레이트를 계산한다. 예상 용량과 인코더가 같은 계산 결과를 사용한다.

숨김 상태로 실행한 프로세스에서는 Windows가 첫 `ShowWindow`에 시작 상태를 적용해 편집 창을 숨길 수 있다. `EditorWindow.BringToFront`는 최소화된 창을 복원하고 숨은 창을 표시한 후 포커스를 가져온다. 편집 창을 처음 열 때도 같은 경로를 거치며 사용자 지정 위치에 표시한다.

Windows에서 수정 전·후 Native AOT 실행 파일을 숨김 상태로 시작해 첫 편집 창 표시를 대조했다. 별도 테스트에서 숨긴 창과 최소화한 창이 같은 위치에 복원되는 것을 확인했다. 1.2.19 배포본의 기록·업데이트·피드백·녹화 selftest를 통과했다. 같은 1344×766 전투 프레임을 새 높음 설정으로 인코딩해 6초 파일이 약 10.75MB인 것을 확인했다. 실제 트레이 클릭과 라이브 녹화 성능은 이 검증에 포함하지 않았다.

### 1.2.18 — 트레이 편집 메뉴 재배포

일부 초기 1.2.17 설치본과 최종 배포본의 버전 번호가 같아 **편집 창 열기**가 빠진 설치본이 업데이트 대상에 포함되지 않았다. `UpdateService.ParseRelease`와 `UpdateInstaller.CanReplaceInstalled`는 버전 번호가 더 높은 릴리스만 받는다. 동일한 메뉴를 포함한 소스를 1.2.18로 배포해 기존 설치자가 자동으로 받을 수 있게 했다.

1.2.18 로컬 Native AOT 배포본에서 기록·업데이트·피드백·녹화 selftest를 통과했다. 다른 사용자의 실제 설치 교체는 이 테스트에 포함되지 않는다.

### 1.2.17 — 화면 캡처·기록 단축키 설정

트레이·편집 창의 **캡처 단축키 설정하기**에서 화면 캡처/녹화 정지와 기록 열기 키를 따로 지정한다. `CaptureHotkey`는 키와 수식 키를 저장하며 이전 설정의 기본값은 PrtSc/Shift+PrtSc다. `TrayApp.PrintScreen.cs`에서 일반 조합은 Windows에 등록한다. 충돌이나 예약으로 변경할 조합을 사용할 수 없으면 이전 설정을 복원한다.

정확히 `Win+Shift+S`로 설정한 경우와 사용자가 허용한 PrtSc 우선 사용은 기존 저수준 훅을 사용한다. 키 지정 중에는 입력을 받는 설정 창이 전경일 때만 조합을 읽는다. 다른 입력은 통과시키고 조합 기록은 설정에 저장된 두 단축키로 제한한다. 설정 창과 등록 경로는 `Editor/HotkeySettingsWindow.cs`, `Services/CaptureHotkey.cs`, `Services/PrintScreenHook.cs`를 참고한다.

1.2.17 Native AOT 배포본에서 단축키 유효성·중복·설정 복원, 업데이트·피드백·녹화 selftest를 통과했다. 실제 전역 키 입력은 별도로 확인하지 않았다.

### 1.2.17 — 캡처 기록 스크롤과 트레이 편집 메뉴

편집 창 `HistoryPanel`은 목록과 분리된 스크롤 영역과 최소 44px(DPI 배율 적용) 손잡이를 제공한다. 손잡이를 드래그하거나 트랙을 클릭해 한 화면 가까이 이동할 수 있다. 편집 창이 마우스를 캡처하므로 패널 밖에서도 드래그가 이어지며, 마우스를 놓거나 캡처를 잃으면 종료한다.

트레이의 **편집 창 열기**는 이미 열린 창을 앞으로 가져오거나 편집 가능한 최근 캡처를 연다. 기록에 열 수 있는 이미지가 없으면 파일 선택창을 제공한다. 1.2.32부터 별도 **이미지 파일 열기** 메뉴로 언제든 직접 고를 수 있다. 파일로 연 이미지의 편집 결과는 캡처 저장 폴더에 새 파일로 저장한다.

루트 EXE와 배포 ZIP을 갱신했다. 배포본 selftest에서 손잡이 최소 크기, 스크롤 양 끝, 짧은 목록에서 스크롤바 생략을 확인했다. 실제 마우스와 트레이 조작은 별도로 검증하지 않았다.

### 1.2.16 – MP4 녹화 소리

- 창을 클릭하면 해당 앱의 소리가 기본이다. 영역을 드래그하면 겹치는 창에서 프로세스별 후보를 찾고, 중앙점에 해당하는 앱을 우선한다. 후보가 없거나 Windows가 프로세스 녹음을 지원하지 않으면 PC 소리 제외가 기본이다. 같은 프로세스 트리에서 나는 여러 창의 소리가 함께 녹음될 수 있다.
- `Recording/RecordSetupWindow.cs`에서 선택한 앱 소리, PC 소리 전체(기본 출력 장치), PC 소리 제외와 별도 마이크 체크박스를 제공한다. 마이크 기본값은 꺼짐이다. GIF에는 오디오 설정을 표시하지 않는다.
- `Interop/Wasapi.cs`가 녹화 시작 시 앱 프로세스 트리, 기본 출력 장치 또는 기본 마이크를 연다. `Recording/AudioTimeline.cs`는 일시정지 시간을 빼고, `Recording/Mp4Audio.cs`는 44.1kHz 스테레오 입력을 섞어 AAC 한 트랙으로 기록한다. 용량 추정에 오디오를 포함한다.
- `--recording-selftest 결과경로`는 일시정지 시간 매핑, AAC 포함·제외 MP4, WASAPI 입력 초기화를 확인한다. 사용자 데이터와 분리된 임시 경로에서 실행한다.
- 로컬 Native AOT 배포본에서 녹화·기록·업데이트·피드백 selftest를 통과했다. 앱·PC 출력·마이크 입력 초기화를 확인했다. 재생 중인 여러 앱의 실음 분리와 마이크 혼합 재생은 별도로 검증하지 않았다.

### 1.2.7 — 말풍선 몸통·꼬리 분리

클릭한 위치에서 글자 입력이 시작되도록 몸통을 배치한다. 몸통 배치 후 꼬리 시작점·끝점·시작 폭을 각각 드래그한다. `BubbleAnnotation`의 `BodyPosition`, `TailTip`, `TailSide`, `TailPosition`, `TailWidth`와 DTO 필드를 확인한다. 이전 기록은 꼬리 기준 배치를 유지하고 `AnchorBody`로 위치를 고정한 뒤 새 편집을 적용한다. `BubbleSelfTest`가 클릭 위치·꼬리 독립 조절·과거 기록 호환을 검증한다.

### 1.2.8 — 객체 멀티 선택·이미지 간 복사

- 객체 선택 도구 **V**, 이미지 영역 선택 **E**. V에서 빈 곳 드래그는 완전히 포함된 객체를 선택한다. Shift+클릭 추가·해제, 선택 객체 드래그로 함께 이동한다.
- 우클릭의 추가한 객체 모두 선택, V 상태 Ctrl+A, 복사·붙여넣기·삭제를 제공한다. 다른 도구의 Ctrl+A는 기존 이미지 영역 선택 의미를 유지한다.
- `_selected`는 단일 선택, `_objectSelection`은 멀티 선택이다. `SelectedObjects()`는 `_items` 순서를 유지한다. `ClearSelection()`으로 상태를 정리해 오래된 선택 참조가 남지 않게 한다.
- 전용 클립보드 형식은 `LunaCapture.EditableObjects.v1`. JSON 객체와 이미지 미리보기를 함께 넣고 다른 이미지에 붙여도 각각 수정할 수 있다. `ObjectTransfer`가 스키마·좌표·용량을 검증한다.
- 캡처·자동 저장·녹화의 클립보드 갱신은 `preserveObjects`로 복사 객체를 유지한다. 명시적인 이미지 복사는 일반 클립보드 동작으로 대체한다.
- 붙여넣기는 상대 위치·크기·겹침 순서를 유지하고 대상 이미지에 맞춰 위치를 보정한다. 1.2.31부터 그림만 복사한 경우에는 대상보다 큰 묶음을 비율대로 축소하고 E 영역에도 맞춘다. 다른 객체가 섞인 경우 크기는 유지한다. 픽셀 이미지도 전송 후 원본과 독립적으로 복원한다.

### 1.2.9 — 멀티 선택 비율 유지 크기 조절

네 모서리 손잡이 드래그 시 반대쪽 모서리를 고정하고 비율을 유지한다. 글자·번호·선 굵기·스티커·말풍선 몸통과 꼬리·강조 테두리도 함께 조절한다. 이후 개별 편집을 유지한다.

`ObjectScale.FromPointer`는 대각선에 드래그 변화량을 투영한다. `_objectResizeSource`의 시작 스냅샷에서 매번 재계산해 오차 누적을 피한다. 전체 그룹에 공통 최소·최대 배율을 적용해 반전과 개별 제한으로 인한 왜곡을 막는다. 폰트 제한은 편집기 배율 기준 8~144이며 모자이크 블록은 정수로 반올림한다.

`Annotation.DetailScale`과 DTO 기본값 1이 고정 장식 배율을 보존한다. `ObjectScale.Apply`는 복제본을 변환하고 펜 좌표 목록을 원본과 공유하지 않는다. Esc 조절 취소, Ctrl+Z 드래그 한 번 되돌리기. `ObjectScaleSelfTest`는 네 모서리·최소 크기·꼬리·번호·펜·확대/축소 후 직렬화·100% 모양 유지를 검증한다.

### 1.2.10 — 기록 휴지통·삭제 확인

`HistoryPanel`과 별도 `HistoryWindow`의 각 항목 오른쪽 아래에 작은 휴지통이 있다. `HistoryDeleteButton`이 아이콘·클릭 영역·확인창을 공유한다. 별도 창의 Delete 키와 우클릭 삭제도 같은 확인창을 거치며 기본 선택은 아니요다.

확인 후 `{id}.json`, `{id}.orig.png`, `{id}.thumb.png`를 삭제하고 별도 저장 PNG·GIF·MP4는 유지한다. `HistoryStore.Delete`가 성공 여부를 반환하며 실패를 알린다. 현재 편집 중인 기록을 삭제해도 편집 이미지는 메모리에 남고, `UpdateImage`는 삭제된 기록을 재생성하지 않는다. selftest가 삭제 범위·저장 파일 보존·기록 재생성 방지를 검증한다.

### 1.2.11~1.2.15 — 영역 블러와 바깥 가림

M 메뉴에서 가림 방식(모자이크·블러), 적용 범위(안쪽·바깥쪽), 강조선을 따로 설정한다. 모드 숫자는 기존 설정 파일과 호환되며 UI에서는 방식과 범위를 따로 다룬다. 바깥쪽에서 남길 영역을 드래그한다. V로 예외를 선택해 옮기거나 크기를 조절하며 마지막 예외를 삭제하면 바깥 가림이 제거된다. 강조선을 켜면 현재 색상으로 선과 은은한 빛을 그린다.

1.2.12부터 M 바깥쪽의 영역 지정 화면에서는 바깥 가림 적용 전 합성과 보라색 안내 테두리를 표시한다. 상단 ‘결과 보기’·‘영역 추가’ 버튼 또는 Space로 두 화면을 전환한다. 버튼은 이 도구에서 글자 크기 자리를 사용하므로 사진을 덮지 않는다. `MaskPlacementSurface`는 `_work`에 표시용 합성을 캐시하고, `_committed`는 저장과 복사에 쓸 가림 결과를 유지한다. 안내 테두리와 보기 상태는 출력이나 저장에 포함되지 않는다.

M 메뉴의 적용 강도 슬라이더(이미지 픽셀 4~40, 기본 12)가 모자이크 블록 크기 또는 블러 반경을 바꾼다. 마지막 강도와 강조선 굵기 선택은 앱 설정에 별도로 저장한다. 상단 굵기 버튼과 1/2/3은 바깥쪽 강조선 두께(2/4/7 × DPI 배율)를 조절한다. 강조선 체크박스는 표시 여부를, 상단 색상 팔레트는 선 색상을 담당한다. 기존 기록의 가림 강도와 선 두께는 저장 값대로 읽는다.

1.2.14부터 트레이 종료 시 `EditorWindow.Close`를 호출해 열린 기록 변경을 저장한다. 기록은 저장된 가림 범위와 합성 결과부터 복원하며, 남길 영역을 새로 그릴 때 영역 지정 화면으로 전환한다. 적용 범위를 바꾸면 기존 영역의 `Outside`를 변경한다. 바깥 그룹은 항상 함께 전환하며, 안쪽 객체를 선택했으면 그 객체만, 없으면 안쪽 영역 전체를 대상으로 한다. 슬라이더는 드래그 동안 대상의 복제본을 `_work`에 실시간 합성하고 놓을 때 원본 객체에 적용해 Undo 한 건을 만든다. Esc·캡처 상실은 미리보기를 취소하며 저장·복사는 확정 결과를 사용한다.

1.2.15부터 강조선이 켜진 바깥쪽에서 발광 강도 0~100%를 조절한다. 0%는 색상 선만, 그 이상은 밝은 중심선과 바깥의 색상 빛을 그린다. `MaskGlow`는 사각형 바깥에서 테두리와의 거리에 따라 밝기를 줄이며, 안쪽은 강조선 자체만 표시한다. 슬라이더는 가림 강도와 같은 실시간 미리보기·Undo 경로를 사용한다. `GlowStrength` 기본값은 45이며 설정·기록·클립보드와 바깥 그룹 붙여넣기에 반영한다. 발광 강도는 선 두께나 블러 반경과 별도다.

`MosaicAnnotation`은 좌표와 필터 종류, 적용 방향, 강도, 강조 설정을 저장한다. 이전 모자이크 기록에는 새 필드의 기본값을 적용해 기존 동작을 유지한다. `Composer`는 일반 주석과 국소 가림을 합성한 후 전체 가림을 한 번 적용하고 모든 예외 사각형의 원래 합성 픽셀을 되돌린다. 강조선을 그린 결과가 미리보기·복사·파일 출력에 반영된다. 이미지 원본과 가공 설정은 편집 가능한 기록에 유지된다.

바깥 가림의 종류·강도·강조 켜짐 상태는 이미지별로 공유한다. 다른 이미지에서 가져온 예외는 대상에 기존 바깥 가림이 있으면 그 설정을 따른다. `BlurFilter`는 가로·세로 슬라이딩 평균을 쓰며, 드래그 중에는 선택 테두리만 미리 표시하고 놓으면 필터를 합성한다. `MaskSelfTest`는 국소 블러 경계, 두 바깥 필터의 복수 예외, 강조 색상, 객체 직렬화 후 동일 출력을 검증한다.

1.2.11~1.2.15 로컬 Native AOT 빌드와 history/update/feedback selftest를 통과했다. 1.2.15에서 발광 강도에 따른 중심선 밝기와 바깥 퍼짐, 영역 안쪽 보존, 디스크 기록 복원을 확인했다. 실제 트레이 종료·마우스 조작은 별도로 검증하지 않았다.

### 앞선 기능 (1.2.0~1.2.6)

자동 업데이트·백업·복구, 편집 창 설정 메뉴, 앱 내 서버리스 피드백·관리자, 앱 기반 파일명, 메뉴 자동 접기, 번호 배지 독립 이동, 누적 업데이트 내역, 파일명 옵션 3종을 추가했다. 버전별 세부 사항은 CHANGELOG와 해당 소스를 참고한다. 확인되지 않은 1.0.1·1.1.0~1.1.3의 개별 이력을 새로 만들어 넣지 않는다.

## 데이터와 호환성

| 종류 | 기본 경로·형식 |
| --- | --- |
| 설정 | `%APPDATA%\LunaCapture\settings.json` / 테스트 대체 `LUNA_SETTINGS_DIR` |
| 기록 | `%LOCALAPPDATA%\LunaCapture\History` / 테스트 대체 `LUNA_HISTORY_DIR` |
| 기록 파일 | `{id}.json` 메타·주석, `{id}.orig.png` 원본, `{id}.thumb.png` 미리보기 |
| 이미지·GIF 저장 | 기본 사진 폴더의 `LunaCapture`, 사용자 지정 가능 |
| MP4 저장 | 기본 동영상 폴더의 `LunaCapture`, 사용자 지정 가능 |

`AnnotationJson`의 평탄한 DTO와 JSON 소스 생성기를 사용한다. 이미지 좌표·UI 좌표·줌·DPI를 구분한다. 주석 타입·필드 추가 시 Clone/Offset/Bounds/HitTest/Draw, DTO 왕복, 객체 전송, 그룹 변환, Undo를 함께 검토한다. 이전 기록을 위한 기본값을 유지한다.

## 빌드와 검증

필요 환경: Windows x64, .NET 10 SDK, Visual Studio 데스크톱 C++ 워크로드와 Windows SDK.

```powershell
dotnet build LunaCapture.slnx
./publish.ps1
```

`publish.ps1`은 Native AOT 빌드 후 루트 EXE·dist·`배포/LunaCapture-<버전>/`·ZIP을 갱신한다. 현재 버전 CHANGELOG 항목이 필요하다. 루트 EXE가 잠기면 앱을 강제 종료하지 말고 갱신 실패를 보고한다.

다음 예시는 사용자 데이터와 분리된 배포 실행 파일 selftest다. 독립 PowerShell에서 실행하거나 완료 후 환경 변수를 원래 상태로 복원한다. **history 테스트는 기록을 생성·삭제하므로 두 환경 변수를 모두 먼저 설정해야 한다.**

```powershell
$testRoot = Join-Path $PWD ('build/selftest-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testRoot | Out-Null
$env:LUNA_SETTINGS_DIR = Join-Path $testRoot 'settings'
$env:LUNA_HISTORY_DIR = Join-Path $testRoot 'history'
$testExe = Join-Path $PWD 'build/publish/LunaCapture.exe'
foreach ($kind in @('history', 'update', 'feedback')) {
    $result = Join-Path $testRoot ($kind + '.txt')
    $errorLog = Join-Path $testRoot ($kind + '-stderr.txt')
    $process = Start-Process -FilePath $testExe -ArgumentList "--$kind-selftest", $result `
        -RedirectStandardError $errorLog -Wait -PassThru -WindowStyle Hidden
    if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $result)) {
        Get-Content -LiteralPath $errorLog
        throw "$kind selftest failed"
    }
    Get-Content -LiteralPath $result
}
```

- history: `Program.cs`에 `BubbleSelfTest`·`ObjectTransferSelfTest`·`ObjectScaleSelfTest`·`ConnectorSelfTest`를 연결한다. 30개 주석 샘플의 저장·재합성, 테두리·채우기·선택 판정, 번호·설정·파일명·기록 삭제를 확인한다.
- update: `Services/UpdateSelfTest.cs`. 버전·자산·ZIP 검증, 작업 중 적용 차단, 교체·복구, 누적 변경 내역.
- feedback: `Services/FeedbackSelfTest.cs`. 입력·성공·실패·빈도 제한·오프라인 처리. 모의 통신을 사용하며 공개 피드백에 시험 요청을 보내지 않는다.

1.2.10 작업에서 삭제 검증 포함 history를 로컬 배포 실행 파일로 통과했고, GitHub Actions에서 history/update/feedback 모두 통과했다. 당시 빌드에는 ILCompiler 10.0.7의 NU1903 경고가 있었다. 의존성 수정 시 SDK·AOT 컴파일러의 현재 상태를 다시 확인한다. selftest가 실제 클릭·DPI별 시각 검증을 대신하지는 않는다.

## 자동 배포·업데이트·문서 갱신

`main`의 `src/LunaCapture/LunaCapture.csproj` 변경 푸시가 `.github/workflows/release.yml`을 실행한다. 수동 실행도 가능하다. Windows 러너에서 빌드→history/update/feedback 및 구버전 호환 테스트→`tools/publish-release.ps1`로 Release를 게시한다. 기존 동일 버전을 덮어쓰지 않는다. EXE·ZIP·`SHA256SUMS.txt`를 공개한다.

전용 업데이트 서버 없이 GitHub Releases를 사용한다. `ReleaseChannel.Repository`는 `Yeohyundong/LunaCapture`다. 설치된 앱은 시작 시와 4시간마다 확인하고 백그라운드로 내려받는다. 모든 작업 창이 닫힌 뒤 적용하며 사용자 설정·기록을 유지한다. 포터블은 자동 교체하지 않는다. ZIP SHA-256·버전 검증, 이전 EXE 백업·시작 실패 복구가 있다. 코드 서명은 아직 없다.

1.2.16부터 수동 확인 또는 준비 알림을 열면 검증을 마친 업데이트의 변경 내역과 **업데이트하고 다시 시작** 버튼을 표시한다. `UpdateChoice`는 자동 적용, 사용자 확인 중, 명시적 적용을 구분한다. ‘나중에’나 닫기는 현재 실행 중 해당 버전을 보류한다. 버튼으로 예약하면 자동 업데이트가 꺼져 있어도 안전 조건에 따라 한 번 적용한다. 편집·녹화·기록 창 등의 안전 검사를 마친 뒤 업데이트 도우미를 사용한다. 이미 진행 중인 백그라운드 확인에도 수동 요청을 전달한다.

1.2.17부터 기존 설치본이 있으면 ZIP·프로젝트 폴더에서 실행한 상태에서도 수동 확인이 가능하다. 비교 기준은 실행본과 설치본 중 높은 버전이다. 명시적으로 적용을 선택하면 도우미가 전달된 해시와 실행본의 해시를 비교하고 기존 설치본의 버전을 확인한다. 작업이 끝나면 고정 설치 경로의 실행 파일을 갱신하고 설치본을 재실행한다. 백그라운드 자동 확인은 설치본에서 수행한다.

배포본 selftest에서 실행본과 설치본 버전 비교, 도우미 일치 검사, 다운그레이드 방지와 기존 파일 교체를 확인했다. 실제 설치본 교체와 재시작은 이 PC에서 실행하지 않았다.

`CHANGELOG.json`을 EXE에 포함하고 ZIP·Release에도 반영한다. 현재 버전 초과~대상 버전 이하의 모든 변경 내역을 합쳐 보여주며 스크롤과 과거 내역 조회를 지원한다. 문구는 짧은 사용자 중심 설명으로 작성한다.

**매 버전마다 이 문서의 기준 버전·갱신일·최근 기능·검증·제약을 같은 변경에서 갱신한다.** 관련 사용자 안내와 구조 변경 시 AGENTS도 갱신한다. 상세 완료 조건은 [AGENTS.md](../AGENTS.md)에 있다. 문서만 수정하면 앱 버전은 올리지 않는다.

## 피드백 서버 운영

- 앱의 ‘이거 고쳐주세요!’에서 익명 접수, 답장 이메일 선택. 실패 시 입력 유지, 같은 요청 재전송 중복 방지. 최대 4,000자이며 이미지·로그·설정은 전송하지 않는다.
- Sites 서버리스 API와 비공개 D1을 사용한다. 공개 피드백 조회 API는 없다. 관리자는 ChatGPT 로그인과 매 요청 서버 권한 검증을 거친다. 메일 알림은 보내지 않는다.
- `serverless/feedback-api/`는 배포 소스 사본이다. 실제 Sites 소스 저장소는 별도이므로 이 GitHub에 푸시해도 서버는 배포되지 않는다. 기존 Sites 프로젝트를 열어 수정·게시하고 사본도 동기화한다. 관리자 설정·제한·테스트는 [서버 안내](../serverless/README.md)를 따른다.
- 접수 확인은 관리자 페이지 또는 Sites DB 도구(overview→feedback, 최대 25건/페이지)를 사용한다. 실제 내용·이메일을 문서에 옮기지 않는다. 과거의 ‘새 요청 없음’을 현재 결과로 재사용하지 않는다.

## 작업 시작·종료 체크

시작 시 Git 상태·현재 버전·요청 범위를 확인하고 해당 소스와 검증 코드를 읽는다. 미커밋 변경을 보존한다. 버전 변경 시 문서를 함께 갱신하고 실행한 검증과 미검증 사항을 구분해 보고한다. 커밋·푸시는 요청받았을 때 수행한다. 이 인수인계 문서 추가는 앱 동작이나 버전을 변경하지 않는다.
