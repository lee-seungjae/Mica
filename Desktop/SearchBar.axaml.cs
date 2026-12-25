using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.VisualTree;

namespace Mica;

public sealed partial class SearchBar : UserControl
{
    public SearchBar() => InitializeComponent();

    internal bool Composing => this.GetVisualDescendants().OfType<TextPresenter>()
        .Any(p => !string.IsNullOrEmpty(p.PreeditText));

    internal void FocusQuery()
    {
        // 처음 펼칠 때도 첫 글자가 본문에 들어가기 전에 입력란을 배치하고 포커스를 옮긴다.
        UpdateLayout();
        QueryBox.Focus();
        QueryBox.SelectAll();
    }
}
