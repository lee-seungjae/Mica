using System.Globalization;

namespace Oonmo;

// 글자별 서식과 무관하게 보이는 텍스트에서만 단어를 찾는다.
// 인덱스는 결합 문자와 이모지를 포함한 글자 단위이고, 반환 위치는 편집기의 UTF-16 오프셋이다.
internal readonly struct WordBoundaries(string text)
{
    private enum Group { Word, Space, Symbol, Break, Image }
    private readonly int[] starts = StringInfo.ParseCombiningCharacters(text);

    private int Index(int offset)
    {
        int index = Array.BinarySearch(starts, offset);
        return index >= 0 ? index : ~index - 1;
    }

    private int Position(int index) => index == starts.Length ? text.Length : starts[index];

    // 검색으로 결합 문자나 이모지를 쪼개지 않는다. 단어 검색은 단어 내부 경계도 제외한다.
    public bool IsBoundary(int offset, bool wholeWord)
    {
        if (offset == 0 || offset == text.Length) return true;
        int i = Array.BinarySearch(starts, offset);
        return i > 0 && (!wholeWord || Classify(i - 1) != Group.Word || Classify(i) != Group.Word);
    }

    private Group Classify(int index)
    {
        int at = starts[index];
        if (text[at] == '\n') return Group.Break;
        if (text[at] == '\uFFFC') return Group.Image;
        if (char.IsWhiteSpace(text, at)) return Group.Space;
        return char.IsLetterOrDigit(text, at) || text[at] == '_' ? Group.Word : Group.Symbol;
    }

    private int Skip(int index, int direction, Group group)
    {
        while ((uint)index < (uint)starts.Length && Classify(index) == group) index += direction;
        return index;
    }

    public (int Start, int End) At(int offset)
    {
        if (text.Length == 0) return (0, 0);
        int i = Index(offset);
        var group = Classify(i);
        if (group == Group.Image) return (Position(i), Position(i + 1));
        if (group == Group.Break) return (offset, offset);
        return (Position(Skip(i, -1, group) + 1), Position(Skip(i, 1, group)));
    }

    // 오른쪽은 현재 단어와 뒤 공백을, 왼쪽은 앞 공백과 이전 단어를 건너뛴다.
    // 강제 줄바꿈은 별도의 한 단계로 두어 다음 줄의 글자까지 지우지 않는다.
    public int Move(int offset, bool forward)
    {
        int i = Index(forward ? offset : offset - 1);
        if (Classify(i) is Group.Break or Group.Image) return Position(forward ? i + 1 : i);
        if (forward)
        {
            i = Skip(i, 1, Classify(i));
            return Position(Skip(i, 1, Group.Space));
        }
        i = Skip(i, -1, Group.Space);
        if (i >= 0 && Classify(i) == Group.Image) return Position(i);
        if (i >= 0 && Classify(i) != Group.Break) i = Skip(i, -1, Classify(i));
        return Position(i + 1);
    }
}
