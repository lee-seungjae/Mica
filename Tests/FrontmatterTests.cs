using System.IO.Compression;
using Oonmo;
using static Checks;

internal static class FrontmatterTests
{
    private const string Example = """
        ---
        title: '제주의 초여름'
        author: 김하늘
        date: 2026-06-01
        tags: [제주, 여행, 산책]
        draft: true
        ---

        # 비자림에서 보낸 오후

        짙은 초록빛 숲길을 걷다가 **새소리**가 들리는 곳에서 잠시 쉬었습니다.

        ## 산책 기록

        | 장소 | 소요 시간 | 메모 |
        | --- | --- | --- |
        | 비자림 | 1시간 20분 | 돌담을 따라 천천히 걷기 |
        | 세화 해변 | 40분 | 해 질 무렵 바다 보기 |

        다음에는 오름에도 가 보고 싶습니다.
        """;

    internal static void Model()
    {
        const string prefix = "---\r\n# 메모\r\ntitle: '한글 🌸'  # 보존\r\ndraft: false\r\ntags: [가, '나, 다']\r\nowner:\r\n  name: Lee\r\n  id: 007\r\nnote: |- # 그대로\r\n  첫 줄\r\n  다음 줄\r\nempty:  # 값 없음\r\n---\r\n\r\n";
        const string body = "# 제목\r\n\r\n__굵게__  \n본문\r\n";
        var e = new Editor(Markdown.ReadFile(prefix + body));
        Frontmatter Meta() => e.Doc.Frontmatter!;
        string Raw() => Markdown.Write(e.Doc);
        Eq(Meta().Columns, 6, "YAML 속성 수");
        Eq(e.Doc.Blocks[0].Kind, Kind.H1, "메타데이터를 일반 문단과 분리");
        Eq(Raw(), prefix + body, "열기만 했을 때 개행과 공백 보존");
        e.EditProperty(Meta().Items[1], "봄's #1");
        Eq(Raw(), prefix.Replace("한글 🌸", "봄''s #1") + body, "따옴표와 주석 보존");
        e.Undo();
        e.EditProperty(Meta().Items[3], "true");
        Eq(Raw(), prefix.Replace("false", "true") + body, "이모지 다음 속성 위치");
        e.Undo();
        e.EditProperty(Meta().Items[5].Children[1], "라, 마");
        Eq(Raw(), prefix.Replace("나, 다", "라, 마") + body, "배열 항목 하나만 편집");
        e.Undo();
        e.EditProperty(Meta().Items[7].Children[1], "홍길동");
        Eq(Raw(), prefix.Replace("Lee", "홍길동") + body, "중첩 속성 편집");
        e.Undo();
        e.EditProperty(Meta().Items[9], "한 줄\n두 줄");
        Eq(Raw(), prefix.Replace("첫 줄\r\n  다음 줄", "한 줄\r\n  두 줄") + body, "여러 줄 값 편집");
        e.Undo();
        e.EditProperty(Meta().Items[11], "내용");
        Eq(Raw(), prefix.Replace("empty:", "empty: 내용") + body, "비어 있는 속성 편집");
        e.Undo();
        bool invalid = false;
        try { e.EditProperty(Meta().Items[0], "draft"); }
        catch (InvalidDataException) { invalid = true; }
        Eq(invalid && Raw() == prefix + body, true, "중복 키 거부와 원문 유지");
        e.MoveProperty(1, 1);
        Eq(Meta().Items[2].Text, "tags", "속성 이동");
        e.MoveProperty(2, -1);
        Eq(Raw(), prefix + body, "열을 되돌리면 원문 동일");
        e.AddProperty();
        Eq(Meta().Columns, 7, "속성 추가");
        e.DeleteProperty(6);
        Eq(Raw(), prefix + body, "추가 속성 삭제");
        e.RemoveFrontmatter();
        Eq(Raw(), "\r\n" + body, "메타데이터 제거 후 본문 보존");
        e.Undo();
        e.Move(1);
        e.Insert("한");
        Eq(Raw(), prefix + body.Replace("제목", "제한목"), "본문만 편집할 때 메타데이터 원문 보존");
        e.SetSourceMode(true);
        Eq(e.Caret, prefix.ReplaceLineEndings("\n").Length + 4, "메타데이터 뒤의 소스 위치");
        e.ReplaceMatches(new(e.Doc, "title:"), "name:");
        e.SetSourceMode(false);
        Eq(Meta().Items[0].Text, "name", "소스에서 바꾼 속성 반영");
        e.Undo();
        Eq(Meta().Items[0].Text, "title", "본문에서 소스 편집 취소");
        using var data = new MemoryStream();
        using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true)) RecoveryFormat.Write(zip, e.Doc);
        using var archive = new ZipArchive(data, ZipArchiveMode.Read);
        var recovered = RecoveryFormat.Read(archive);
        Eq((recovered.Frontmatter!.Columns, Markdown.Write(recovered)), (6, Raw()), "복구본의 메타데이터 보존");

        foreach (var input in new[] { "---\n수필\n---\n본문", "본문\n---\na: b\n---", "---\ntitle: 미완성", "\n---\na: b\n---" })
            Eq(Markdown.Read(input).Frontmatter == null, true, "기존 구분선 유지 " + input);
        var rules = new Editor(Markdown.Read("---\n\n제목\n\n---"));
        rules.Move(rules.Doc.Start(1) + 2);
        rules.Insert(": 내용");
        var reread = Markdown.Read(Markdown.Write(rules.Doc));
        Eq((reread.Frontmatter == null, reread.Blocks.Count, reread.Text), (true, 3, rules.Doc.Text), "구분선 사이의 속성 형태 문단 유지");
        var link = Markdown.Read("---\r\n\r\n[여행](https://example.org)\r\n\r\n---");
        Eq((link.Frontmatter == null, link.Blocks.Count, link.Blocks[1].Text), (true, 3, "여행"), "구분선 사이의 링크를 본문으로 유지");
        foreach (var yaml in new[]
        {
            "tags: [a, b", "a: 1\na: 2", "a: [1,\n2]", "title: [\nx]",
            "a: \"\\U80000000\"", "a: !<http://[> x"
        })
        {
            string input = $"---\n{yaml}\n---\ntext";
            var invalidYaml = Markdown.Read(input);
            Eq((invalidYaml.Frontmatter?.Error != null, invalidYaml.Text, Markdown.Write(invalidYaml)), (true, "text", input),
                $"손상된 YAML 원문과 본문 분리 {yaml}");
            var editor = new Editor(invalidYaml);
            editor.Move(invalidYaml.Text.Length);
            editor.Insert("!");
            Eq(Markdown.Write(editor.Doc), input + "!", $"본문을 고쳐도 손상된 YAML 원문 유지 {yaml}");
        }
        const string list = "---\ntags:\n  - one\n  - two\n# keep\nnext: 3\n---\nbody";
        var blockList = new Editor(Markdown.ReadFile(list));
        blockList.EditProperty(blockList.Doc.Frontmatter!.Items[1], "- three\n  - four");
        Eq(Markdown.Write(blockList.Doc), list.Replace("one", "three").Replace("two", "four"), "배열 뒤 주석 유지");
        blockList.EditProperty(blockList.Doc.Frontmatter!.Items[3], "-2.5");
        Eq(blockList.Doc.Frontmatter!.Items[3].Kind, FrontKind.Number, "음수도 숫자로 유지");
        blockList.DeleteProperty(0);
        Eq(Markdown.Write(blockList.Doc), "---\n# keep\nnext: -2.5\n---\nbody", "열 삭제 시 다음 키 앞 주석 유지");
        const string reference = "---\nbase: &original {title: '여행'}\ncopy: *original\n---\n본문";
        var anchored = new Editor(Markdown.ReadFile(reference));
        invalid = false;
        try { anchored.DeleteProperty(0); }
        catch (InvalidDataException) { invalid = true; }
        Eq(invalid && Markdown.Write(anchored.Doc) == reference, true, "사용 중인 YAML 앵커 삭제 방지");
        invalid = false;
        try { blockList.EditProperty(blockList.Doc.Frontmatter!.Items[1], "두 개"); }
        catch (InvalidDataException) { invalid = true; }
        Eq(invalid, true, "잘못된 숫자 입력 거부");
        var added = new Editor(Markdown.Read(""));
        added.InsertFrontmatter();
        added.EditProperty(added.Doc.Frontmatter!.Items[1], "제주 🌸 \"첫날\"\\사진");
        Eq(Markdown.Write(added.Doc), "---\ntitle: \"제주 🌸 \\\"첫날\\\"\\\\사진\"\n---\n", "새 속성의 이모지와 특수문자 저장");
        var only = new Editor(Markdown.Read("---\na: b\n---"));
        only.Insert("본문");
        Eq(Markdown.Write(only.Doc), "---\na: b\n---\n본문", "메타데이터만 있는 파일에 본문 추가");
        var paste = new Editor(Markdown.Read(""));
        paste.Paste(Example);
        Eq(paste.Doc.Frontmatter?.Columns, 5, "빈 문서에 전체 문서 붙여넣기");
        paste.Undo();
        Eq(paste.Doc.Text, "", "메타데이터가 있는 문서 붙여넣기 취소");
    }

    internal static void Window(DesktopApplicationLifetime lifetime)
    {
        var win = new MainWindow(new RemoteImageSource());
        var model = win.Model;
        var files = new TestDialogs();
        model.Dialogs = files;
        var surface = win.Surface;
        var ctrl = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        void Open(string text)
        {
            files.NextOpen = new MemoryFile("제주 여행.md", text);
            model.LoadFixture();
        }
        FrontValue Item(int i) => model.Editor.Doc.Frontmatter!.Items[i];
        Rect Cell(int i) => surface.PropertyBounds(Item(i));
        Point At(Point p) => ToWindow(surface, p);
        void Click(Rect box)
        {
            win.MouseDown(At(box.Center));
            win.MouseUp(At(box.Center));
        }
        void Drag(int i, float dx)
        {
            var from = At(surface.TableThumb(i)!.Value.Center);
            var to = from + new Point(dx, 0);
            win.MouseDown(from);
            win.MouseMove(to);
            win.MouseUp(to);
        }

        win.Show();
        try
        {
            Open(Example);
            if (Environment.GetEnvironmentVariable("OONMO_FRONT_PREVIEW") is { } path)
            {
                using var frame = win.Capture();
                PngCodec.Save(frame, path);
            }
            Eq(Cell(0).Bottom, Cell(1).Top, "속성명과 값의 경계");
            Click(Cell(1));
            Eq(win.Input("PropertyInput").IsFocused, true, "셀 클릭으로 직접 입력");
            win.Fill("PropertyInput", "가을 산책");
            win.KeyDown(PhysicalKey.Escape);
            Eq((model.Dirty, Item(1).Text), (false, "제주의 초여름"), "Esc로 셀 편집 취소");
            Click(Cell(1));
            win.Fill("PropertyInput", "가을 산책");
            win.KeyDown(PhysicalKey.Enter);
            Eq(Item(1).Text, "가을 산책", "Enter로 셀 확정");
            win.KeyDown(PhysicalKey.KeyZ, ctrl);
            Eq(model.Dirty, false, "셀 편집은 한 번에 취소");
            Click(Cell(9));
            Eq(Item(9).Checked, false, "불리언 전환");
            Click(Cell(0));
            win.Fill("PropertyInput", "author");
            win.KeyDown(PhysicalKey.Enter);
            Eq(win.Visible("PropertyError"), true, "중복 이름 안내");
            win.KeyDown(PhysicalKey.Escape);
            Click(surface.AddPropertyBounds);
            win.Fill("PropertyInput", "location");
            win.KeyDown(PhysicalKey.Enter);
            Eq(Item(10).Text, "location", "추가 열에 이름 입력");
            Click(Cell(11));
            win.Fill("PropertyInput", "세화");
            win.KeyDown(PhysicalKey.KeyS, ctrl);
            WaitForUi(() => !model.Busy);
            Eq(System.Text.Encoding.UTF8.GetString(files.NextOpen!.ReadAllBytes()).Contains("location: \"세화\""), true,
                "셀에서 저장할 때 입력 반영");

            win.RightClick(At(Cell(10).Center));
            win.Click("MoveLeft");
            Eq(Item(8).Text, "location", "우클릭으로 속성 이동");
            win.RightClick(At(Cell(8).Center));
            win.Click("DeleteProperty");
            Eq(model.Editor.Doc.Frontmatter!.Columns, 5, "우클릭으로 속성 삭제");
            win.Resize(560);
            string wide = string.Join("\n", Enumerable.Range(0, 10).Select(i => $"property{i}: value{i}"));
            string table = "| firstcolumnlongname | secondcolumnlongname | thirdcolumnlongname | fourthcolumnlongname |\n|---|---|---|---|\n| a | b | c | d |";
            Open("---\n" + wide + "\n---\n\n본문\n\n" + table + "\n\n다음\n\n" + table);
            float left = surface.GetBlockBounds(0).Left;
            win.Wheel(At(Cell(0).Center), 0, 96);
            Eq(Cell(0).Left < 0, true, "트랙패드 수평 이동");
            win.Wheel(At(Cell(2).Center), -96, modifiers: KeyModifiers.Shift);
            Eq(Cell(0).Left, left + 0.5f, "Shift+휠로 수평 이동");
            Drag(-1, 450);
            Eq(Cell(0).Left < 0 && Cell(18).Right < 529, true, "Frontmatter 가로 스크롤");
            Eq(surface.GetBlockBounds(0).Left, left, "본문 가로 위치 고정");
            Drag(-1, -500);
            Click(Cell(0));
            for (int i = 0; i < 9; i++) win.KeyDown(PhysicalKey.Tab);
            Eq(win.Input("PropertyInput").Value, "property9", "Tab으로 마지막 열까지 이동");
            Eq(Cell(18).Right <= 528, true, "Tab으로 이동한 속성 자동 노출");
            win.KeyDown(PhysicalKey.Tab, KeyModifiers.Shift);
            Eq(win.Input("PropertyInput").Value, "property8", "Shift+Tab으로 이전 속성 이동");
            win.KeyDown(PhysicalKey.Escape);
            Drag(1, 400);
            Eq(surface.GetBlockBounds(1).Left < 0, true, "일반 표 가로 스크롤");
            Eq(surface.GetBlockBounds(10).Left, left + 0.5f, "표별 가로 위치 분리");
            model.Editor.Move(model.Editor.Doc.Start(1));
            Eq(surface.GetBlockBounds(1).Left, left + 0.5f, "일반 표에서 캐럿을 따라 첫 열로 복귀");
            Eq(model.Dirty, false, "스크롤과 이동은 편집 기록에서 제외");
            win.Resize(790);
            Open("""
                ---
                destination: Jeju
                author: {name: 김하늘, role: Editor}
                published: true
                updated: 2026-06-01
                categories: [Travel, Nature]
                photographer: 이지윤
                language: ko-KR
                reading_time: 5
                ---

                # 제주 동쪽 산책 지도

                숲에서 바다까지, 하루 동안 걸었던 길을 정리했습니다.

                | 경로 | 출발 | 도착 | 거리 | 시간 | 사진 | 지도 파일 | 편집 상태 |
                | --- | --- | --- | ---: | --- | --- | --- | --- |
                | Bijarim | 09:30 | 10:50 | 3.2km | 80분 | IMG_20260601_001.jpg | forest_trail_01.gpx | 완료 |
                | Sehwa | 12:00 | 12:40 | 1.5km | 40분 | IMG_20260601_014.jpg | coastal_walk_02.gpx | 완료 |
                | Woljeong | 14:00 | 15:05 | 2.1km | 65분 | IMG_20260601_025.jpg | beach_walk_03.gpx | 검토 |

                ## 산책 메모

                비자림은 오전에 한적하고, 세화 해변은 물이 빠질 때 걷기 좋았습니다.
                """);
            Eq(surface.TableThumb(-1) != null && surface.TableThumb(2) != null, true, "독립된 두 스크롤 막대");
            int time = model.Editor.Doc.Start(6);
            Eq(surface.GetTextBounds(time, 1).Top, surface.GetTextBounds(time + 1, 1).Top, "짧은 한글 머리글은 한 줄로 유지");
            if (Environment.GetEnvironmentVariable("OONMO_FRONT_PREVIEW") is { } widePath)
            {
                using var frame = win.Capture();
                PngCodec.Save(frame, Path.ChangeExtension(widePath, "wide.png"));
            }
            Click(surface.PropertyBounds(Item(3).Children[1]));
            win.Fill("PropertyInput", "김해솔");
            win.KeyDown(PhysicalKey.Enter);
            Eq(Item(3).Children[1].Text, "김해솔", "하위 표 셀 편집");
            const string broken = "---\ntags: [a, b\n---\n본문";
            Open(broken);
            Click(new Rect(40, 36, 110, 24));
            Eq((model.SourceMode, Markdown.Write(model.Editor.Doc), model.Dirty), (true, broken, false),
                "오류 안내를 누르면 원문 그대로 소스 모드 진입");
            win.Click("BodyMode");

            const string split = "---\r\na: [1,\r\n2]\r\n---\r\n본문";
            Open("---\r\na: [1,2]\r\n---\r\n본문");
            win.Click("SourceMode");
            model.Editor.Move(model.Editor.Doc.Start(1) + "a: [1,".Length);
            win.KeyDown(PhysicalKey.Enter);
            win.KeyDown(PhysicalKey.KeyS, ctrl);
            WaitForUi(() => !model.Busy);
            Eq((model.SourceMode, model.Dirty, System.Text.Encoding.UTF8.GetString(files.NextOpen!.ReadAllBytes())),
                (true, false, split), "소스에서 YAML 배열을 줄바꿈한 뒤 원문 그대로 저장");
            win.Click("BodyMode");
            Eq((model.SourceMode, model.Editor.Doc.Frontmatter?.Error != null, model.Editor.Doc.Text),
                (false, true, "본문"), "손상된 YAML을 저장한 뒤 오류 안내와 함께 본문 전환");
            model.LoadFixture();
            Click(new Rect(40, 36, 110, 24));
            Eq((model.SourceMode, Markdown.Write(model.Editor.Doc)), (true, split), "다시 열어 오류 안내에서 소스 편집");
            model.Editor.Move(model.Editor.Doc.Start(2));
            win.TextInput("  ");
            win.Click("BodyMode");
            Eq(Item(1).Children[1].Text, "2", "들여쓰기를 고치면 배열 편집 복구");

            win.Resize(1040);
            model.Blank();
            win.Click("FrontButton");
            Eq(Item(0).Text, "title", "도구 모음에서 Frontmatter 삽입");
            win.KeyDown(PhysicalKey.Escape);
            win.KeyDown(PhysicalKey.KeyZ, ctrl);
            Eq(model.Editor.Doc.Frontmatter == null, true, "삽입 취소");
        }
        finally
        {
            win.Close();
            PumpUi();
            lifetime.MainWindow!.Activate();
            ((MainWindow)lifetime.MainWindow.Content!).Surface.Focus();
        }
    }
}
