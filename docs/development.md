# oonmo 개발 안내

[제품 소개와 빠른 시작](../README.md) · [사용 설명서](user-guide.md) · [개발 현황](../TODO.md)

## 빌드와 실행

.NET 10 SDK를 사용합니다. 아래 명령은 모두 저장소 루트에서 실행합니다. 처음 빌드할 때 NuGet 패키지를 내려받습니다. 데스크톱 앱은 AwAUI 0.3.23을 사용합니다.

```sh
dotnet build Oonmo.slnx
dotnet run --project Desktop
```

oonmo는 운영체제에 설치된 글꼴을 사용합니다. Linux에서는 Noto Sans CJK KR을 권장합니다. Mermaid를 표시하려면 [사용 설명서](user-guide.md)의 **Mermaid 다이어그램** 항목에서 운영체제별 웹 런타임을 확인하세요.

### 앱 아이콘

창과 상단 도구 모음, Windows 실행 파일은 [같은 아이콘](../Desktop/Assets/Oonmo.ico)을 사용합니다. [투명 PNG 원본](../Desktop/Assets/Oonmo.png)을 바꾸면 ImageMagick으로 크기별 아이콘을 다시 만드세요.

```sh
magick Desktop/Assets/Oonmo.png -define icon:auto-resize=256,128,96,64,48,40,32,24,20,16 Desktop/Assets/Oonmo.ico
```

## 테스트

```sh
dotnet run --project Tests
```

먼저 문서 모델을 검사합니다. 이어서 `AwAUI.Headless`의 소프트웨어 렌더러로 실제 앱과 같은 창과 편집 화면을 구성해 키보드와 포인터로 편집하는 동작과 한글 조합 이벤트 순서를 확인합니다. OS별 실제 한글 입력기와 파일 대화상자는 별도로 확인하세요.

| 검사 범위 | 명령 |
| --- | --- |
| 문서 모델만 검사 | `dotnet run --project Tests -- --model-only` |
| 무작위 문서를 저장하고 다시 열기 | `dotnet run --project Tests -- --roundtrip 1 10000` |
| 중첩 인용·목록·표의 시작 경계까지 검사 | `dotnet run --project Tests -- --roundtrip --containers 1 10000` |
| 창 관리와 프로세스 간 요청 전달 | `dotnet run --project Tests -- --windows-only` |
| 기본 검사와 제주 여행 편집 화면 캡처 | `dotnet run --project Tests -- preview.png` |

`--roundtrip` 뒤의 마지막 두 숫자는 각각 첫 시드와 문서 수입니다. 두 예시는 모두 시드 1부터 10,000개를 검사합니다.

전체 검사에 다음 항목을 추가하려면 해당 환경 변수를 설정한 뒤 `dotnet run --project Tests`를 실행합니다.

- `OONMO_TEST_IPC=1`로 설정하면 별도 프로세스에서 실행 중인 앱에 파일 열기 요청을 보냅니다.
- `OONMO_TEST_WEBVIEW=1`로 설정하면 실제 웹 엔진으로 Mermaid를 검사합니다. 화면을 사용할 수 있는 환경이 필요합니다.

### README 편집 화면 갱신

[헤드리스 검사](../Tests/Program.cs)는 [제주 여행 기록](jeju.md)을 연 직후 지정한 경로에 PNG를 저장합니다. 이미지 경로를 생략하면 검증만 수행합니다. README의 [편집 화면](images/oonmo-jeju.png)을 갱신하려면 다음 명령을 사용하세요.

```sh
dotnet run --project Tests -- docs/images/oonmo-jeju.png
```

## 문제 진단

그래픽 드라이버 문제로 화면이 제대로 표시되지 않으면 소프트웨어 렌더러로 실행해 비교합니다.

```sh
dotnet run --project Desktop -- --software
```

마우스 입력이 간헐적으로 멈출 때는 `dotnet run --project Desktop -- --trace-pointer`로 실행합니다. 창 제목에 UI 타이머와 마우스 이벤트 누적 횟수가 표시됩니다. Windows에서는 창 테두리와 내부에 도착한 메시지, AwAUI와 편집기에 전달된 이벤트를 구분합니다. 좌표나 문서 내용은 기록하지 않습니다.

## 구현 살펴보기

[여섯 가지 제품 원칙](product-pillars.md)은 편집과 저장 결과를 판단하는 기준입니다. [편집기 아키텍처](architecture.md)는 입력부터 화면 갱신과 파일 저장까지의 흐름을, [컨테이너 경로와 시작 경계](container-paths.md)는 중첩된 목록과 인용을 표현하는 방법을 설명합니다.

- `Core`에서 각 블록은 보이는 텍스트, 서식, 원문과 줄 끝 문자를 보관합니다. 선택 영역과 IME 위치는 화면의 텍스트에 대한 UTF-16 오프셋입니다. 단축키와 마크다운 변환은 이 모델을 사용합니다.
- [메인 창](../Desktop/MainWindow.cs)과 [도구 모음](../Desktop/Toolbar.cs), [저장 확인 창](../Desktop/FileDialogs.cs)은 AwAUI 컴포넌트로 구성합니다. [헤드리스 검사](../Tests/Headless.cs)에서도 같은 컴포넌트를 사용합니다.
- 본문은 [EditorSurface](../Desktop/EditorSurface.cs)가 직접 그립니다. 클릭과 드래그, 캐럿, 한글 조합 위치에는 본문을 그릴 때 계산한 `AwAUI.Text.TextLayout`을 사용합니다. 이미지 디코딩과 정적 SVG 배지 렌더링에는 `AwAUI.Imaging`과 `AwAUI.Svg`를 사용합니다.

[줄바꿈과 공백 비교 문서](github-line-breaks.md)를 oonmo와 GitHub에서 열어 본문 배치를 대조할 수 있습니다.

### Mermaid 렌더링

공식 [Mermaid.js](https://www.npmjs.com/package/mermaid/v/12.4.1) 12.4.1을 앱에 포함합니다. [라이선스](../Desktop/Mermaid/Web/Mermaid-LICENSE.txt)와 실행 파일은 `Mermaid/Web` 폴더에 함께 배포됩니다. 별도 프로세스에서 `AwAUI.WebView.Desktop`으로 도표를 그리며 문서를 외부 서비스에 보내지 않습니다. 캐시된 그림만 표시할 때는 렌더러를 시작하지 않습니다. 마지막 요청을 처리한 뒤 30초 동안 새 작업이 없으면 별도 프로세스를 종료합니다. [Mermaid 설계와 검증 기준](mermaid.md)에서 프로세스와 캐시 동작을 확인할 수 있습니다.

### 파일 형식과 라이선스

인터레이스 PNG, 1·2·4비트 PNG, 투명색을 지정한 회색조·RGB PNG는 PngSharp 0.6.1로 읽습니다. YAML Frontmatter는 YamlDotNet 18.1.2로 읽습니다. [AwAUI 라이선스](../AwAUI-LICENSE.txt), [PngSharp 라이선스](../PngSharp-LICENSE.txt), [YamlDotNet 라이선스](../YamlDotNet-LICENSE.txt)를 참고하세요.
