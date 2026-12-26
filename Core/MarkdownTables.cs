using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;

namespace Oonmo;

public static partial class Markdown
{
    // GFM은 인라인 코드를 해석하기 전에 표의 파이프를 나눈다. 코드 안의 \|도 여기서 복원한다.
    private static string[]? TableFields(string line)
    {
        if (line.StartsWith("    ") || line.StartsWith('\t') || string.IsNullOrWhiteSpace(line)) return null;
        var fields = new List<string>();
        int start = 0;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] != '|' || i > 0 && line[i - 1] == '\\') continue;
            string value = line[start..i].Trim(' ', '\t');
            if (start != 0 || value.Length != 0) fields.Add(value);
            start = i + 1;
        }
        string last = line[start..].Trim(' ', '\t');
        if (last.Length != 0) fields.Add(last);
        return fields.Count > 0 ? [.. fields] : null;
    }

    private static ColumnAlignment[]? TableHeader(string line, string divider)
    {
        if (!divider.Contains('-') || !(divider.Contains('|') || divider.Contains(':')) ||
            Prefix.IsMatch(line) || Fence.IsMatch(line) || Rule.IsMatch(line)) return null;
        var markers = TableFields(divider);
        if (markers == null || TableFields(line)?.Length != markers.Length) return null;
        var alignments = new ColumnAlignment[markers.Length];
        for (int i = 0; i < markers.Length; i++)
        {
            var marker = markers[i];
            if (!Regex.IsMatch(marker, @"^:?-+:?$")) return null;
            alignments[i] = (marker.StartsWith(':'), marker.EndsWith(':')) switch
            {
                (true, true) => ColumnAlignment.Center,
                (false, true) => ColumnAlignment.Right,
                (true, false) => ColumnAlignment.Left,
                _ => ColumnAlignment.Default
            };
        }
        return alignments;
    }

    private const string TabEntity = "&#9;";

    // 표 구문에서 잘려 나갈 양 끝 공백과 탭만 변환한다. 인라인 코드나 직접 입력한
    // 엔티티는 각각 백틱과 역슬래시로 보호되어 있으므로 경계에 포함되지 않는다.
    private static Rich ParseCell(string field, ReferenceTable? references)
    {
        field = field.Replace(@"\|", "|");
        if (!field.Contains('&')) return Parse(field, default, 0, default, references: references);
        // 끝의 엔티티 앞에 역슬래시가 짝수 개 있으면 실제 공백, 홀수 개 있으면 문자다.
        string Decode(Match match) => match.Value.Replace(SpaceEntity, " ").Replace(TabEntity, "\t");
        field = Regex.Replace(field, @"^(?:&nbsp;|&#9;)+|(?<!\\)(?:\\\\)*(?:&nbsp;|&#9;)+$", Decode);
        return Parse(field, default, 0, default, references: references);
    }

    // GFM 표는 HTML 블록이나 각주 정의 앞에서 끝난다. 인라인 태그를 포함한 일반 행은 유지한다.
    private static readonly Regex TableBoundary = new(
        @"^ {0,3}(?:\[\^(?:\\.|[^\[\]\\])+\]:|<(?:" +
        @"!--|\?|![A-Z]|!\[CDATA\[|(?:script|style|pre|textarea)(?=[ \t>]|$)|" +
        @"/?(?:address|article|aside|base|basefont|blockquote|body|caption|center|col|colgroup|dd|details|" +
        @"dialog|dir|div|dl|dt|fieldset|figcaption|figure|footer|form|frame|frameset|h[1-6]|head|header|" +
        @"hr|html|iframe|legend|li|link|main|menu|menuitem|nav|noframes|ol|optgroup|option|p|param|" +
        @"search|section|summary|table|tbody|td|tfoot|th|thead|title|tr|track|ul)(?:[ \t]|/?>|$)|" +
        """/?[A-Za-z][\w-]*(?:[ \t]+[\w:.-]+(?:[ \t]*=[ \t]*(?:"[^"]*"|'[^']*'|[^\s"'=<>`]+))?)*[ \t]*/?>[ \t]*$))""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string[]? TableBodyFields(string line) =>
        Prefix.IsMatch(line) || Fence.IsMatch(line) || Rule.IsMatch(line) || TableBoundary.IsMatch(line)
            ? null : TableFields(line);

    private static bool ReadTable(Func<int, string> Raw, Func<int, string> Eol, int count, ref int index,
        ImmutableList<Block>.Builder blocks, Func<int, ImageOffsets>? offsets, ReferenceTable? references)
    {
        var alignments = TableHeader(Raw(index), Raw(index + 1));
        if (alignments == null) return false;

        void AddRow(int line, string[] fields, bool header)
        {
            int cursor = 0;
            for (int col = 0; col < alignments.Length; col++)
            {
                string field = col < fields.Length ? fields[col] : "";
                var value = ParseCell(field, references);
                if (offsets != null && field != "")
                {
                    // 파이프 이스케이프와 공백 엔티티를 풀기 전의 위치를 기록한다.
                    int start = Raw(line).IndexOf(field, cursor, StringComparison.Ordinal);
                    if (value.HasImages) Parse(field, default, 0, offsets(line).At(start), references: references);
                    cursor = start + field.Length;
                }
                string end = col + 1 == alignments.Length ? Eol(header ? line + 1 : line) : "";
                blocks.Add(new Block(Kind.Cell, value, end, col == 0 ? Raw(line) : "")
                {
                    Path = [header && col == 0 ? PathStep.Table([.. alignments]) : new(ContainerKind.Table)],
                    Divider = header && col == 0 ? Eol(line) + Raw(line + 1) : null,
                    Extra = col == 0 && fields.Length > alignments.Length ? string.Join(" | ", fields[alignments.Length..]) : null
                });
            }
        }
        AddRow(index, TableFields(Raw(index))!, true);
        index++;
        int padding = 0;
        while (index + 1 < count)
        {
            if (TableBodyFields(Raw(index + 1)) is not { } fields) break;
            // 긴 머리글과 한 칸짜리 행이 반복되는 입력에서 빈 셀이 무제한으로 늘지 않게 한다.
            padding += Math.Max(0, alignments.Length - fields.Length);
            if (padding > 65536) break;
            AddRow(++index, fields, false);
        }
        return true;
    }

    private static string CellMarkdown(Rich value)
    {
        var output = new StringBuilder();
        for (int start = 0; start < value.Length;)
        {
            int end = value.Text.IndexOf('\n', start);
            if (end < 0) end = value.Length;
            string part = Inline(value.Slice(start, end - start), Kind.Cell).Replace("|", @"\|");
            int left = 0, right = part.Length;
            while (start == 0 && left < right && part[left] is ' ' or '\t') left++;
            while (end == value.Length && right > left && part[right - 1] is ' ' or '\t') right--;
            for (int i = 0; i < left; i++) output.Append(part[i] == '\t' ? TabEntity : SpaceEntity);
            output.Append(part.AsSpan(left, right - left));
            for (int i = right; i < part.Length; i++) output.Append(part[i] == '\t' ? TabEntity : SpaceEntity);
            if (end < value.Length) output.Append("<br>");
            start = end + 1;
        }
        return output.ToString();
    }

    private static void WriteTableRow(StringBuilder output, Document doc, ref int index)
    {
        int first = index;
        while (index + 1 < doc.Blocks.Count && doc.Blocks[index + 1].Cell is { Column: > 0 }) index++;
        var row = doc.Blocks.GetRange(first, index - first + 1);
        if (row.All(b => b.Source != null)) output.Append(row[0].Source);
        else
        {
            output.Append("| ").AppendJoin(" | ", row.Select(b => CellMarkdown(b.Content)));
            if (row[0].Extra is { } extra) output.Append(" | ").Append(extra);
            output.Append(" |");
        }
        if (row[0].Cell is not { Header: true } head) return;
        if (row[0].Divider is { } raw) output.Append(raw);
        else
        {
            output.Append(doc.NewLine).Append("| ");
            output.AppendJoin(" | ", row.Select(b => b.Cell!.Alignment switch
            {
                ColumnAlignment.Left => ":---", ColumnAlignment.Center => ":---:",
                ColumnAlignment.Right => "---:", _ => "---"
            }));
            output.Append(" |");
        }
    }
}
