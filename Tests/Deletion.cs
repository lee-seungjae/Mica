using Oonmo;
using static Checks;

static class Deletion
{
    public static void Run()
    {
        foreach (bool backward in new[] { true, false })
        foreach (bool byWord in new[] { false, true })
        {
            var direct = new Editor(Markdown.Read("한"));
            direct.Move(backward ? 1 : 0);
            direct.Toggle(Mark.Bold);
            direct.Delete(backward, byWord);
            direct.Insert("글");
            Eq(Markdown.Write(direct.Doc), "**글**", "글자가 하나도 남지 않아도 직접 켠 굵기 유지");

            // 글자 서식이 바뀌어도 단어는 이어지므로 단어 삭제에는 문장부호를 쓴다.
            var automatic = new Editor(Markdown.Read(byWord ? "**앞**!" : "**앞**뒤"));
            automatic.Move(backward ? 2 : 1);
            automatic.Delete(backward, byWord);
            automatic.Insert("한");
            Eq(Markdown.Write(automatic.Doc), "**앞**한", "일반 글자를 지운 뒤 굵은 글자 끝에서 평문 입력");

            var paragraph = new Editor(Markdown.Read("__가__\r\n\r\n**나**"));
            int start = backward ? 2 : 1;
            paragraph.Move(start);
            int changes = 0;
            paragraph.Changed += () => changes++;
            paragraph.Delete(backward, byWord);
            Eq(changes, 1, "문단 병합 알림은 한 번만 전달");
            Eq((paragraph.Caret, paragraph.Style.Marks), (1, Mark.Bold), "병합한 경계에서 양쪽 서식 계산");
            Eq(Markdown.Write(paragraph.Doc), "**가나**", "문단 경계만 삭제");
            paragraph.Undo();
            Eq((paragraph.Caret, Markdown.Write(paragraph.Doc)), (start, "__가__\r\n\r\n**나**"),
                "병합 취소로 원래 캐럿과 서식 기호, 개행 복원");
            paragraph.Redo();
            Eq(paragraph.Doc.Text, "가나", "문단 병합 다시 실행");
        }

        var mixed = new Editor(Markdown.Read("[**가나**](https://example.org)"));
        mixed.Move(1);
        mixed.Toggle(Mark.Italic);
        mixed.Delete(true);
        Eq(mixed.Style, new Ink(Mark.Italic), "직접 켠 기울임만 남고 경계의 굵기와 주소는 해제");
        mixed.Undo();
        Eq(mixed.Style, new Ink(Mark.Bold | Mark.Italic, "https://example.org"), "삭제 취소 후 입력 서식 복원");
        mixed.Redo();
        mixed.Insert("한");
        Eq(mixed.Current.Content.Styles[0], new Ink(Mark.Italic), "다시 실행 뒤 첫 글자 서식");

        foreach (string prefix in new[] { "# ", "###### ", "- ", "3. ", "- [x] ", "> " })
        {
            var editor = new Editor(Markdown.Read($"앞\n\n{prefix}**뒤**"));
            editor.Move(2);
            editor.Delete(true);
            Eq((editor.Current.Kind, editor.Caret, editor.Doc.Blocks.Count), (Kind.Body, 2, 2),
                $"{prefix} 앞에서 첫 Backspace는 본문으로 전환");
            editor.Delete(true);
            Eq(Markdown.Write(editor.Doc), "앞**뒤**", $"{prefix} 두 번째 Backspace는 앞 문단과 병합");
        }

        CodeBoundaries();
    }

    private static void CodeBoundaries()
    {
        const string code = "~~~cs\nab\ncd\n~~~";
        foreach (string source in new[] { "앞\n\n" + code, code + "\n\n**뒤**", code + "\n\n```js\nx\n```" })
        {
            var editor = new Editor(Markdown.Read(source));
            int right = editor.Doc.Start(1);
            foreach (bool backward in new[] { true, false })
            foreach (bool word in new[] { true, false })
            {
                int at = backward ? right : right - 1;
                editor.Move(at);
                editor.Delete(backward, word);
                Eq((editor.Caret, editor.CanUndo, Markdown.Write(editor.Doc)), (at, false, source),
                    "코드 경계는 어느 쪽에서 지워도 원문과 캐럿, 실행 취소 기록 유지");
            }
            editor.Select(right, right - 1);
            editor.Delete(true);
            Eq(editor.CanUndo, false, "코드 경계만 선택해서 삭제해도 블록 유지");
            editor.BeginImeReplacement();
            editor.Compose("ㅎ", 1, 1);
            editor.CancelComposition();
            editor.EndImeReplacement();
            Eq((editor.CanUndo, editor.Anchor, editor.Caret), (false, right, right - 1),
                "보호된 경계에서 조합 취소 시 빈 실행 취소 기록을 남기지 않음");
        }

        foreach (string fence in new[] { code, "```cs\n\n```" })
        {
            var empty = new Editor(Markdown.Read(fence));
            empty.Enter(after: true);
            empty.Delete(true);
            Eq(Markdown.Write(empty.Doc), fence, "코드 다음 빈 문단만 제거");
            var before = new Editor(Markdown.Read("&nbsp;\n\n" + fence));
            before.Delete(false);
            Eq(Markdown.Write(before.Doc), fence, "코드 앞 빈 문단만 제거");
        }

        var partial = new Editor(Markdown.Read("**가나**\n\n" + code + "\n\n*다라*"));
        partial.Select(1, partial.Doc.Start(1) + 1);
        partial.Delete(false);
        var saved = Markdown.Write(partial.Doc);
        Eq(saved, "**가**\n\n```cs\nb\ncd\n```\n\n*다라*", "본문과 코드에 걸친 선택 삭제 후 언어와 서식 유지");
        Eq(Markdown.Read(saved).Blocks[1].Kind, Kind.Code, "다시 열어도 코드 유지");
        partial.Undo();
        partial.Select(partial.Doc.Start(2) + 1, partial.Doc.Start(1) + 1);
        partial.Delete(true);
        Eq(Markdown.Write(partial.Doc), "**가나**\n\n```cs\na\n```\n\n_라_", "역방향 선택 삭제 후 양쪽 종류 유지");
        partial.Undo();
        partial.Move(partial.Doc.Start(1) + 3);
        partial.Delete(true);
        Eq(partial.Current.Text, "abcd", "코드 안의 줄바꿈은 일반 삭제");

        foreach (var (source, expected) in new[]
        {
            ("**가나**\n\n~~~cs\nxy\n~~~", "**가한**\n\n```cs\ny\n```"),
            ("~~~cs\nxy\n~~~\n\n**가나**", "```cs\nx한\n```\n\n**나**")
        })
        foreach (bool ime in new[] { false, true })
        {
            var edit = new Editor(Markdown.Read(source));
            edit.Select(4, 1);
            if (ime)
            {
                edit.Compose("ㅎ", 1, 1);
                edit.Compose("한", 1, 1);
                edit.FinishComposition();
            }
            else edit.Insert("한");
            Eq(Markdown.Write(edit.Doc), expected, "일반 입력과 조합 모두 선택 밖의 코드와 본문을 유지");
            edit.Undo();
            Eq((Markdown.Write(edit.Doc), edit.Anchor, edit.Caret, edit.CanUndo), (source, 4, 1, false),
                "블록에 걸친 교체 한 번 취소로 원문과 역방향 선택 복원");
        }
    }
}
