# Avalonia 커스텀 편집 화면에서 한글 조합 직후 숫자 입력 확인

Avalonia Desktop 12.2.2의 단일 `Control`에 `TextInputMethodClient`를 연결합니다. [기본 TextBox 예제](https://github.com/lee-seungjae/Mica/tree/main/repros/AvaloniaKoreanIme)와 같은 버전과 테마를 씁니다. 이 폴더만 복사해도 실행됩니다.

## 실행

Windows와 .NET 10 SDK에서 이 폴더를 열고 실행합니다.

```powershell
dotnet run
```

## 가장 짧은 확인 방법

1. 흰 입력란을 클릭하고 Microsoft 한국어 IME를 두벌식 한글 모드로 설정합니다.
2. 영문 키 위치로 `gks`(ㅎ, ㅏ, ㄴ)를 누릅니다. 조합 중인 글자에는 파란 밑줄이 보입니다.
3. **‘한’에 밑줄이 있는 상태에서 바로 키보드 윗줄의 숫자 `1`을 한 번 누릅니다.** 중간에 Space나 Enter를 누르지 않습니다.

밑줄이 사라지고 `한1`이 남으면 정상입니다. `한`만 남으면 숫자가 누락된 것입니다. 붙여넣기로는 이 경로를 확인할 수 없습니다.

## 비교

각 시도 전에 Ctrl+A 후 Backspace로 입력란을 비웁니다.

| 두벌식 한글 모드에서 누르는 키 | 기대 결과 |
| --- | --- |
| `gks1` | `한1` |
| `gks` → Space → Backspace → `1` | `한1` |
| 백틱 → `gksrmf` → 백틱 | <code>&#96;한글&#96;</code> |
| 큰따옴표 → `gksrmf` → 큰따옴표 | `"한글"` |

두 번째 입력은 조합을 먼저 확정하고 공백만 지우는 비교용입니다.

## 구현 범위

[ImeSurface.cs](ImeSurface.cs)는 확정된 텍스트와 조합 문자열을 분리합니다. `SetPreeditText`는 임시 조합 표시를 갱신하고, `OnTextInput`은 실제로 전달된 문자를 삽입합니다. 숫자나 기호를 키 코드에서 만들어 넣지 않습니다.

글자, 밑줄, 선택 영역, 캐럿을 직접 그립니다. 클릭으로 위치 이동, Ctrl+A, Backspace, Delete만 지원하는 한 줄 입력 예제입니다. 숨겨진 입력 컨트롤, Mica, Avalonia Pro는 사용하지 않습니다.
