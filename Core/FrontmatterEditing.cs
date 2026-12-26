namespace Oonmo;

public sealed partial class Editor
{
    public void InsertFrontmatter()
    {
        if (SourceMode || Doc.Frontmatter != null) return;
        string nl = Doc.NewLine;
        SetPrefix("---" + nl + "title: \"\"" + nl + "---" + nl + Doc.Preamble);
    }

    public void EditProperty(FrontValue node, string text)
    {
        if (Doc.Frontmatter is not { } front || text == node.Text) return;
        SetPrefix(front.Replace(node, text));
    }

    public void AddProperty()
    {
        if (Doc.Frontmatter is { } front) SetPrefix(front.Add());
    }

    public void MoveProperty(int column, int direction)
    {
        if (Doc.Frontmatter is { } front && direction is -1 or 1) SetPrefix(front.Arrange(column, direction));
    }

    public void DeleteProperty(int column)
    {
        if (Doc.Frontmatter is { } front) SetPrefix(front.Arrange(column, 0));
    }

    public void RemoveFrontmatter()
    {
        if (Doc.Frontmatter is { } front) SetPrefix(front.Remove());
    }

    private void SetPrefix(string prefix)
    {
        if (SourceMode || Composition != null || prefix == Doc.Preamble) return;
        if (Frontmatter.From(prefix) is { } front)
        {
            if (front.Error != null) throw new InvalidDataException(front.Error);
            if (front.Columns == 0 || !string.IsNullOrWhiteSpace(prefix[front.BodyStart..]))
                throw new InvalidDataException("속성 이름과 값을 확인해 주세요.");
        }
        var next = new Document(Doc.Blocks, Doc.NewLine, prefix)
        {
            Definitions = Doc.Definitions,
            Verbatim = Doc.Verbatim is { } text ? prefix + text[Doc.Preamble.Length..] : null
        };
        Apply(Snapshot with { Doc = next });
    }
}
