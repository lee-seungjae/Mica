using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Oonmo;

public sealed class SearchViewModel : INotifyPropertyChanged
{
    private readonly MainWindowViewModel owner;
    private Editor Editor => owner.Editor;
    private int origin;

    internal SearchViewModel(MainWindowViewModel owner) => this.owner = owner;
    public event PropertyChangedEventHandler? PropertyChanged;
    internal event Action? ResultsChanged;
    internal event Action? FocusEditor;
    internal SearchResults? Results { get; private set; }

    public bool IsOpen { get; private set; }
    public bool ShowReplace
    {
        get;
        set { if (field != value) { field = value; Changed(); } }
    }
    public string Query
    {
        get;
        set { if (field != value) { field = value ?? ""; CriteriaChanged(); } }
    } = "";
    public string Replacement { get; set; } = "";
    public bool MatchCase
    {
        get;
        set { if (field != value) { field = value; CriteriaChanged(); } }
    }
    public bool WholeWord
    {
        get;
        set { if (field != value) { field = value; CriteriaChanged(); } }
    }
    public int CurrentIndex { get; private set; } = -1;
    private int Total => Results?.Matches.Length ?? 0;
    public bool HasMatches => Total > 0 && Editor.Composition == null;
    public bool CanReplace => HasMatches && CurrentIndex >= 0;
    public string Counter => Query.Length == 0 ? "" : Total == 0 ? "결과 없음" :
        CurrentIndex < 0 ? $"{Total:N0}개" : $"{CurrentIndex + 1:N0} / {Total:N0}";

    private void Changed([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    internal void Open(bool replace, bool useSelection)
    {
        origin = Editor.Start;
        ShowReplace = replace;
        if (useSelection && Editor.HasSelection && !Editor.Current.IsMermaid &&
            !Editor.Doc.Text.AsSpan(Editor.Start, Editor.End - Editor.Start).ContainsAny('\n', '\uFFFC'))
            Query = Editor.SelectedText;
        IsOpen = true;
        Changed(nameof(IsOpen));
        RefreshResults();
        SelectFrom(origin);
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        Changed(nameof(IsOpen));
        RefreshResults();
        FocusEditor?.Invoke();
    }

    private void CriteriaChanged([CallerMemberName] string? name = null)
    {
        Changed(name);
        if (!IsOpen) return;
        bool hadMatch = CanReplace;
        RefreshResults();
        // 옵션만 바뀌면 본문에서 옮긴 커서와 선택을 그대로 두고 일치 여부만 갱신한다.
        if (name != nameof(Query)) return;
        if (hadMatch && !HasMatches) Editor.Move(origin);
        else SelectFrom(origin);
    }

    private void RefreshResults()
    {
        Results = IsOpen && Query.Length != 0 ? new(Editor.Doc, Query, MatchCase, WholeWord) : null;
        UpdateCurrent();
        ResultsChanged?.Invoke();
    }

    internal void OnEditorChanged()
    {
        if (!IsOpen) return;
        if (Results != null && !ReferenceEquals(Results.Source, Editor.Doc))
        {
            origin = Editor.Start;
            RefreshResults();
        }
        else UpdateCurrent();
    }

    private void UpdateCurrent()
    {
        CurrentIndex = -1;
        if (Results != null && Editor.HasSelection)
        {
            int i = Results.FirstAtOrAfter(Editor.Start);
            if (i < Total && Results.Matches[i].Start == Editor.Start && Results.Matches[i].End == Editor.End)
                CurrentIndex = i;
        }
        Changed(nameof(Counter));
        Changed(nameof(HasMatches));
        Changed(nameof(CanReplace));
    }

    private void SelectFrom(int position, bool backward = false)
    {
        if (Editor.Composition != null || Query.Length == 0) return;
        // 검색창을 닫은 뒤 F3을 누르면 현재 문서에서 다시 찾고, 전체 강조는 켜지 않는다.
        var results = Results ?? new SearchResults(Editor.Doc, Query, MatchCase, WholeWord);
        int count = results.Matches.Length;
        if (count == 0) return;
        int i = results.FirstAtOrAfter(position);
        if (backward) i--;
        var match = results.Matches[(i + count) % count];
        Editor.Select(match.Start, match.End);
    }

    public void Next() => owner.Edit(() => SelectFrom(Editor.End));
    public void Previous() => owner.Edit(() => SelectFrom(Editor.Start, backward: true));

    public void ReplaceOne()
    {
        if (!CanReplace) return;
        owner.Edit(() =>
        {
            Editor.ReplaceMatches(Results!, Replacement ?? "", CurrentIndex);
            SelectFrom(Editor.End);
        });
    }

    public void ReplaceAll()
    {
        if (!HasMatches) return;
        owner.Edit(() =>
        {
            owner.ReportReplacements(Editor.ReplaceMatches(Results!, Replacement ?? ""));
            FocusEditor?.Invoke();
        });
    }
}
