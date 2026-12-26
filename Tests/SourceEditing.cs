using System.IO.Compression;
using System.Text;
using Oonmo;
using static Checks;

internal static class SourceEditing
{
    public static void Model()
    {
        const string raw = "\r\n# 한글\r\n\r\n__굵게__  \n두 번째\r\n\r\n[링크](https://example.org)\r";
        var saved = Markdown.ReadFile(raw);
        var editor = new Editor(saved);
        editor.Select(2, 0);
        editor.SetSourceMode(true);
        Eq(editor.SelectedText, "한글", "소스 전환 시 제목의 역방향 선택 유지");
        Eq((editor.IsCurrent(saved), editor.CanUndo), (true, false), "전환 자체는 수정이 아님");
        Eq(Markdown.Write(editor.Doc), raw, "빈 줄, 혼합 개행, 마지막 개행까지 보존");
        editor.SetSourceMode(false);
        Eq((editor.Doc, editor.Anchor, editor.Caret), (saved, 2, 0), "본문 왕복 후 문서와 선택 복원");
        editor.Insert("한국어", false);
        editor.SetSourceMode(true);
        Eq(editor.Doc.Text.Contains("# 한국어"), true, "저장 전 본문 수정 표시");
        editor.ReplaceMatches(new(editor.Doc, "__"), "**");
        Eq(editor.SourceMode, true, "바꾸기 후에도 소스 유지");
        editor.SetSourceMode(false);
        Eq(Markdown.Write(editor.Doc), raw.Replace("한글", "한국어").Replace("__", "**"), "기호만 바꿔도 원문 유지");
        editor.Undo();
        Eq(Markdown.Write(editor.Doc), raw.Replace("한글", "한국어"), "본문에서 소스 수정 취소");
        editor.SetSourceMode(true);
        editor.Undo();
        Eq((editor.IsCurrent(saved), editor.SourceMode), (true, true), "소스에서 본문 수정 취소");
        editor.Redo();
        editor.SetSourceMode(false);
        editor.Redo();
        Eq(Markdown.Write(editor.Doc).Contains("**굵게**"), true, "모드 전환 뒤에도 다시 실행");

        var repeated = new Editor(Markdown.ReadFile("첫\n문단\n\n첫 문단\n\n**강조** 다음"));
        repeated.Move(2);
        repeated.SetSourceMode(true);
        Eq(repeated.Caret, 2, "내용이 같은 아래 문단으로 넘어가지 않음");
        repeated.SetSourceMode(false);
        int emphasis = repeated.Doc.Text.IndexOf("강조", StringComparison.Ordinal);
        repeated.Select(emphasis, emphasis + 2);
        repeated.SetSourceMode(true);
        Eq(repeated.SelectedText, "강조", "선택한 글자 양쪽의 강조 기호 제외");

        var fenced = new Editor(Markdown.ReadFile("앞 문단\n\n```cs\ncs\n```"));
        fenced.Move(fenced.Doc.Start(1));
        fenced.SetSourceMode(true);
        Eq(fenced.Caret, fenced.Doc.Start(3), "코드가 언어 이름과 같아도 펜스 안으로 이동");

        var indented = new Editor(Markdown.ReadFile("    첫째\n      둘째\n다음"));
        indented.Select(0, 2);
        indented.SetSourceMode(true);
        Eq((indented.Anchor, indented.SelectedText), (4, "첫째"), "들여쓴 코드는 첫 줄부터 소스와 대응");
        indented.SetSourceMode(false);
        indented.Select(3, 7);
        indented.SetSourceMode(true);
        Eq((indented.Anchor, indented.SelectedText), (indented.Doc.Start(1) + 4, "  둘째"), "코드 안의 공백 두 칸만 선택");
        indented.SetSourceMode(false);
        indented.Move(indented.Doc.Start(1));
        indented.SetSourceMode(true);
        Eq(indented.Caret, indented.Doc.Start(2), "닫는 펜스가 없어도 다음 본문 위치 유지");

        var source = new Editor(Markdown.Read(""));
        source.SetSourceMode(true);
        source.Insert("# ");
        source.Compose("한", 1, 1);
        source.FinishComposition();
        source.Enter();
        source.Paste("**글자**\n\n```mermaid\nA-->");
        Eq(source.Doc.Text, "# 한\n**글자**\n\n```mermaid\nA-->", "소스에 입력한 문법과 불완전한 펜스 유지");
        Eq(source.Doc.Blocks.All(b => b.Kind == Kind.Body), true, "소스에서 자동 서식 해제");
        source.Move(4);
        source.Delete(true);
        Eq(source.Doc.Text.StartsWith("# 한**"), true, "소스 줄 경계 삭제");
        source.Undo();
        source.SetSourceMode(false);
        Eq(source.Doc.Blocks[0].Kind, Kind.H1, "본문 전환 시 마크다운 해석");
        Eq(source.Doc.Blocks[^1].IsMermaid, true, "미완성 코드 펜스도 본문 전환 가능");

        var paste = new Editor(Markdown.Read(""));
        paste.SetSourceMode(true);
        paste.Paste("한\r\n둘\n셋\r끝");
        paste.Enter();
        Eq(Markdown.Write(paste.Doc), "한\r\n둘\n셋\r끝\r\n", "붙여넣은 개행 유지와 새 줄의 기본 개행");
        Eq(paste.Caret, paste.Doc.Text.Length, "CRLF 붙여넣기 후 화면 위치");
        var pictures = new Editor(Markdown.Read(""));
        pictures.InsertImages([new("첫", "photo.png") { Data = [1] }, new("둘", "photo.png") { Data = [2] }]);
        pictures.SetSourceMode(true);
        pictures.ReplaceMatches(new(pictures.Doc, "둘"), "두 번째");
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true)) RecoveryFormat.Write(zip, pictures.Doc);
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read);
        var recovered = new Editor(RecoveryFormat.Read(archive));
        Eq(recovered.SourceMode, true, "소스 모드 복구");
        Eq(recovered.Doc.Text, pictures.Doc.Text, "복구한 원문");
        recovered.SetSourceMode(false);
        var images = recovered.Doc.Blocks.SelectMany(b => b.Content.Images()).Select(p => p.Image).ToList();
        Eq((images[0].Data[0], images[1].Data[0], images[1].Alt), ((byte)1, (byte)2, "두 번째"),
            "같은 이름의 미저장 이미지 두 개와 바꾼 대체 텍스트 복구");

        var existing = new Editor(Markdown.ReadFile("![기존](photo.png)"));
        existing.InsertImages([new("추가", "photo.png") { Data = [3] }]);
        existing.SetSourceMode(true);
        Eq(existing.Doc.Text.Contains("![기존](photo.png)"), true, "앞에 끼워 넣은 동명 이미지가 기존 경로를 가리지 않음");
        Eq(existing.Doc.Text.Contains("![추가](photo-2.png)"), true, "새 이미지에 임시 경로 부여");

        foreach (var input in new[]
        {
            "# 사진  ![바다](<old.png> '설명') ##",
            "  ![사진](old.png)  ",
            ">   첫 줄  \r\n>   ![사진](old.png)  ",
            "> - **[![사진](old.png)](https://example.org)**",
            "첫 줄  \r\n   <img width='120' src=\"old.png\" alt='예시'>",
            "> - **첫 줄\r\n>   `![예시](old.png)\n>   코드` [![사진](old.png)](https://example.org)**",
            "| 제목 | 사진 |\n|---|---|\n| 셀 | A\\|B ![가](old.png) |",
            "`![코드](old.png)` [링크](old.png)  ![사진](old.png)"
        })
        {
            var original = Markdown.ReadFile(input);
            var changed = original.Blocks.ToBuilder();
            for (int i = 0; i < changed.Count; i++)
                foreach (var (at, image) in changed[i].Content.Images())
                    changed[i] = changed[i].WithImage(at, image with { Target = "new.png" });
            int path = input.LastIndexOf("old.png", StringComparison.Ordinal);
            Eq(Markdown.Write(Markdown.WithImagePaths(original, changed.ToImmutable())),
                input[..path] + "new.png" + input[(path + 7)..], $"실제 이미지 경로만 교체 {input}");
        }
    }

    public static void Window(MainWindow window, TestDialogs dialogs, Action<PhysicalKey, KeyModifiers> key, KeyModifiers ctrl)
    {
        const string raw = "# 제주, 느린 여행의 기록\r\n\r\n첫날은 **비자림**에 갔습니다. `산책`을 마치고 [여행 기록](https://example.org)을 남겼습니다.\r\n\r\n" +
            "## 내일 할 일\r\n\r\n- [x] 오름에서 일출 보기\r\n- [ ] _해변_ 걷기\r\n\r\n```cs\r\nvar place = \"제주\";\r\n```\r\n";
        dialogs.NextOpen = new MemoryFile("제주 여행.md", "\uFEFF" + raw);
        window.Model.LoadFixture();
        var model = window.Model;
        var editor = model.Editor;
        var surface = window.Surface;
        window.Click("SourceMode");
        Eq((model.SourceMode, surface.IsFocused, model.Dirty), (true, true, false), "버튼으로 소스 모드 전환");
        Eq(window.Visible("BoldButton"), false, "소스에서는 서식 도구 모음 숨김");
        Eq(surface.GetTextBounds(editor.Doc.Start(2)).Y > surface.GetTextBounds(0).Y + 30, true, "빈 줄에도 줄 높이 유지");
        if (Environment.GetEnvironmentVariable("OONMO_SOURCE_PREVIEW") is { } path)
        {
            using var frame = window.Capture();
            PngCodec.Save(frame, path);
        }
        key(PhysicalKey.KeyB, ctrl);
        Eq(editor.CanFormatInline, false, "소스에 서식 적용 차단");
        editor.Select(0, 4);
        key(PhysicalKey.Insert, ctrl);
        Eq(window.Clipboard.GetTextAsync().GetAwaiter().GetResult(), "# 제주", "소스에서 Ctrl+Insert로 기호까지 복사");
        editor.Move(0);
        key(PhysicalKey.Insert, KeyModifiers.Shift);
        Eq(editor.Doc.Text.StartsWith("# 제주# 제주"), true, "소스에서 Shift+Insert로 원문 붙여넣기");
        key(PhysicalKey.KeyZ, ctrl);
        editor.Move(0);
        key(PhysicalKey.KeyH, ctrl);
        window.Fill("QueryBox", "**");
        Eq(model.Search.Counter, "1 / 2", "원문의 서식 기호 찾기");
        window.Fill("ReplacementBox", "__");
        model.Search.ReplaceAll();
        key(PhysicalKey.Escape, KeyModifiers.None);
        key(PhysicalKey.KeyS, ctrl);
        Eq(Encoding.UTF8.GetString(dialogs.NextOpen.ReadAllBytes()), "\uFEFF" + raw.Replace("**", "__"),
            "소스 모드에서 BOM, 빈 줄, 공백과 개행을 보존해 저장");
        Eq((model.Dirty, model.SourceMode), (false, true), "저장 후에도 소스 모드 유지");
        key(PhysicalKey.Slash, ctrl);
        Eq((model.SourceMode, model.Dirty, window.Visible("BoldButton")), (false, false, true), "단축키로 본문 복귀");
        key(PhysicalKey.KeyZ, ctrl);
        Eq(model.Dirty, true, "저장한 소스 변경 취소");
        window.Click("SourceMode");
        key(PhysicalKey.KeyZ, ctrl | KeyModifiers.Shift);
        Eq(model.Dirty, false, "소스 다시 실행으로 저장 시점 복귀");
        window.Clipboard.SetTextAsync("## 새 제목\n").GetAwaiter().GetResult();
        editor.Move(0);
        key(PhysicalKey.KeyV, ctrl);
        Eq(editor.Doc.Text.StartsWith("## 새 제목\n# 제주"), true, "소스의 일반 텍스트 붙여넣기");
        window.Click("BodyMode");
        Eq(editor.Doc.Blocks[0].Kind, Kind.H2, "본문으로 돌아올 때 붙여넣은 제목 변환");

        const string open = "~~~~cs\r\n코드\r\n\r\n";
        dialogs.NextOpen = new MemoryFile("미완성.md", open);
        model.LoadFixture();
        window.Click("SourceMode");
        key(PhysicalKey.KeyS, ctrl);
        Eq(Encoding.UTF8.GetString(dialogs.NextOpen.ReadAllBytes()), open, "소스 저장은 미완성 펜스 유지");
        window.Click("BodyMode");
        key(PhysicalKey.KeyS, ctrl);
        Eq(Encoding.UTF8.GetString(dialogs.NextOpen.ReadAllBytes()), open + "~~~~\r\n", "편집하지 않은 본문도 펜스 닫기");
        window.Click("SourceMode");
        Eq(Markdown.Write(model.Editor.Doc), open + "~~~~\r\n", "저장 후 소스에 닫는 펜스 반영");
        Eq((model.Dirty, model.Editor.CanUndo), (false, false), "펜스 저장은 새 편집이 아님");
        window.Click("BodyMode");

        var longText = string.Join("\n\n", Enumerable.Range(0, 100).Select(i => $"문단 {i} **내용**"));
        dialogs.NextOpen = new MemoryFile("긴 문서.md", longText);
        window.Model.LoadFixture();
        editor = surface.Editor;
        surface.ScrollOffset = surface.GetBlockBounds(42).Top - 5;
        key(PhysicalKey.Slash, ctrl);
        Eq(Math.Abs(surface.GetBlockBounds(84).Top - 5) < 2, true, "캐럿이 화면 밖이면 읽던 문단을 기준으로 전환");
        editor.Move(editor.Doc.Start(90) + 3);
        float y = surface.GetCaretRect().Y;
        key(PhysicalKey.Slash, ctrl);
        Eq(editor.Row, 45, "원문에서 같은 본문 문단으로 이동");
        Eq(Math.Abs(surface.GetCaretRect().Y - y) < 2, true, "스크롤한 상태에서 캐럿 화면 위치 유지");

        var folder = Directory.CreateTempSubdirectory("Oonmo-Source-");
        try
        {
            model.Blank();
            using var bitmap = Bitmap.FromRgbaUnpremultiplied([0, 128, 0, 255], new(1, 1));
            model.Editor.InsertImages([ImageStore.Screenshot(bitmap) with { Target = "leaf.png" }]);
            model.SetSourceMode(true);
            model.Editor.Move(0);
            model.Editor.Insert("__사진__  ", false);
            var before = Markdown.Write(model.Editor.Doc);
            dialogs.NextSave = new MemoryFile("사진.md", "", Path.Combine(folder.FullName, "사진.md"));
            model.Save();
            WaitForUi(() => !model.Busy);
            string expected = before.Replace("leaf.png", Uri.EscapeDataString("사진.assets") + "/leaf.png");
            Eq(Encoding.UTF8.GetString(dialogs.NextSave.ReadAllBytes()), expected, "저장 시 이미지 경로만 변경");
            Eq(Markdown.Write(model.Editor.Doc), expected, "소스에 저장한 이미지 경로 반영");
            Eq(File.Exists(Path.Combine(folder.FullName, "사진.assets", "leaf.png")), true, "미저장 이미지 파일 생성");
            Eq(model.Dirty, false, "이미지 경로 반영 후 저장 상태 유지");
            model.SetSourceMode(false);
        }
        finally { folder.Delete(true); }
    }
}
