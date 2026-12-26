namespace Oonmo;

internal sealed partial class MainWindow
{
    private void ShowSearch(bool replace)
    {
        bool within = Find("FindBar")?.States.HasFlag(PseudoStates.FocusWithin) == true;
        Model.Edit(() =>
        {
            Model.Search.Open(replace, !within);
            FocusAfterLayout("QueryBox", true);
        });
    }

    private void SearchKey(KeyEvent e)
    {
        var s = Model.Search;
        bool query = Field("QueryBox")?.IsFocused == true;
        bool replace = Field("ReplacementBox")?.IsFocused == true;
        if (!Surface.IsFocused && Find("FindBar")?.States.HasFlag(PseudoStates.FocusWithin) != true) return;
        if (e.HasPrimaryModifier && e.PhysicalKey is PhysicalKey.KeyF or PhysicalKey.KeyH)
            ShowSearch(e.PhysicalKey == PhysicalKey.KeyH);
        else if (e.PhysicalKey == PhysicalKey.F3 && e.Modifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            if (s.Query.Length == 0) ShowSearch(false);
            else if (e.Modifiers == KeyModifiers.Shift) s.Previous();
            else s.Next();
        }
        else if (s.IsOpen && e.PhysicalKey == PhysicalKey.Escape) s.Close();
        else if (s.ShowReplace && e.PhysicalKey == PhysicalKey.Tab && query && e.Modifiers == KeyModifiers.None)
            Field("ReplacementBox")?.Focus();
        else if (e.PhysicalKey == PhysicalKey.Enter && e.Modifiers is KeyModifiers.None or KeyModifiers.Shift && (query || replace))
        {
            if (e.Modifiers == KeyModifiers.Shift) s.Previous();
            else if (replace) s.ReplaceOne();
            else s.Next();
        }
        else return;
        Handled(e);
    }

    private Node SearchBar()
    {
        var s = Model.Search;
        var row = Box("row",
            ActionButton("ExpandButton", s.ShowReplace ? "⌄" : "›", () => s.ShowReplace = !s.ShowReplace),
            Edit("QueryBox", s.Query, "찾을 내용", value => s.Query = value),
            ActionButton("CaseButton", "Aa", () => s.MatchCase = !s.MatchCase, picked: s.MatchCase),
            ActionButton("WordButton", "단어", () => s.WholeWord = !s.WholeWord, picked: s.WholeWord),
            Label("Counter", s.Counter, "small"),
            ActionButton("PreviousButton", "↑", s.Previous, s.HasMatches),
            ActionButton("NextButton", "↓", s.Next, s.HasMatches),
            ActionButton("CloseButton", "×", s.Close));
        var box = new Div { Id = "FindBar", Key = "find", Ref = RefFor("FindBar"), Class = "popup find", Children = { row } };
        if (s.ShowReplace)
            box.Children.Add(Box("row", Edit("ReplacementBox", s.Replacement, "바꿀 내용", value => s.Replacement = value),
                ActionButton("ReplaceButton", "바꾸기", s.ReplaceOne, s.CanReplace),
                ActionButton("ReplaceAllButton", "모두 바꾸기", s.ReplaceAll, s.HasMatches)));
        return box;
    }
}
