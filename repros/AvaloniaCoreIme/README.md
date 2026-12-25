# Mica.Core와 Avalonia에서 한글 입력 검증

Avalonia Desktop 12.2.2의 단일 커스텀 편집 화면에 [Mica의 편집기](../../Core/Editor.cs)를 연결했다. 예문은 메모리에서만 편집한다. 실제 파일을 열거나 저장하지 않는다.

## 실행

Windows에서 .NET 10 SDK와 Microsoft 한국어 IME(두벌식)를 사용한다. 저장소 또는 소스 ZIP의 최상위 폴더에서 실행한다.

```powershell
dotnet run --project repros/AvaloniaCoreIme
```

처음에는 두 문단을 모두 선택해 둔다. **각 시험 전에 F5**를 누르면 예문과 전체 선택이 복원되고 실행 취소 기록이 초기화된다. 조합 중에는 먼저 조합을 끝낸다. 밑줄과 아래쪽의 ‘조합 중’ 표시로 조합 여부를 확인할 수 있다.

## Windows에서 확인할 동작

| 시험 | 키 순서 | 기대 결과 |
| --- | --- | --- |
| 선택 교체와 실행 취소 | 한글 모드에서 `gks` 입력 → End로 ‘한’ 확정 → Ctrl+Z 한 번 | 조합을 시작하면 선택 원문이 즉시 사라진다. 실행 취소하면 원래 두 문단과 굵은 서식, 전체 선택이 함께 돌아온다. Ctrl+Y로 ‘한’이 다시 나타난다. |
| 조합 중 단축키 | `gks`로 ‘한’ 조합 중 Ctrl+B → 한/영 키로 영문 전환 → `x` → Enter → `y` | 첫 문단에 `한x`, 두 번째에 `y`가 남는다. 글자 누락이나 중복이 없어야 한다. |
| 숫자 입력 | 한글 모드에서 `gks1`을 연속으로 입력 | `한1`이 한 번만 나타난다. 숫자는 별도 입력이므로 Ctrl+Z 한 번에 숫자만 지워진다. |
| 마지막 문단 | Ctrl+End → Shift+Home → `gks` → End로 확정 또는 Esc로 취소 | 첫 문단은 유지된다. 마지막 문단은 확정하면 ‘한’, 취소하면 빈 문단이 된다. 이어서 영문 `x`, Enter, `y`도 입력할 수 있다. |
| 문단 간 선택 | 첫 문단 중간부터 마지막 문단 중간까지 드래그 → `gks` → End → Ctrl+Z | 선택 범위만 교체되며 한 번에 원문과 드래그한 범위가 복원된다. |

Ctrl+B와 Ctrl+Z가 조합 중에 편집기로 전달되면 무시한다. IME가 먼저 확정하면 평소처럼 처리한다. Esc는 IME가 취소를 전달했을 때의 결과를 확인한다.

## 입력 처리

- [EditorSurface](EditorSurface.cs)는 문서와 서식, 캐럿, 선택, 조합 범위를 `Mica.Core`에서 읽어 그린다. 키 코드로 글자를 합성하지 않는다.
- [ImeClient](ImeClient.cs)는 조합 문자열을 `Editor.Compose`에, 확정된 텍스트는 편집 화면의 `OnTextInput`을 통해 `Editor.Insert`에 전달한다. IME에 반환하는 주변 텍스트에는 조합 중인 글자를 중복해서 넣지 않는다.
- [Avalonia 12.2.2의 Windows 입력 처리](https://github.com/AvaloniaUI/Avalonia/blob/12.2.2/src/Windows/Avalonia.Win32/Input/Imm32InputMethod.cs#L326-L410)는 조합 시작 시 선택이 있으면 Delete를 보내고, 확정 시에는 조합 표시를 지운 직후 결과를 전달한다. 이 순서를 이용해 선택 삭제와 첫 확정을 한 번의 실행 취소로 묶는다. 조합을 취소하면 선택 삭제만 기록에 남는다.

## 자동 검사

```powershell
dotnet run --project repros/AvaloniaCoreIme.Tests
```

헤드리스 창에서 선택, 조합, 확정, 키 입력을 모의한다. Windows의 실제 IME가 이벤트를 전달하는 순서는 위의 실기 시험으로 검증한다.
