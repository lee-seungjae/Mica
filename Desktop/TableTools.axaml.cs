using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Mica;

public sealed partial class TableTools : UserControl
{
    internal event Action? Dismiss;
    private MainWindowViewModel model = null!;

    public TableTools()
    {
        InitializeComponent();
        for (int i = 0; i < Sizes.Rows * Sizes.Columns; i++)
        {
            int row = i / Sizes.Columns + 1, column = i % Sizes.Columns + 1;
            var button = new Button { Classes = { "cell" } };
            AutomationProperties.SetName(button, $"{row}행 {column}열");
            button.PointerEntered += (_, _) => Highlight(row, column);
            button.GotFocus += (_, _) => Highlight(row, column);
            button.Click += (_, _) => Run(editor => editor.InsertTable(row, column));
            Sizes.Children.Add(button);
        }
    }

    internal void Prepare(MainWindowViewModel viewModel)
    {
        model = viewModel;
        var editor = model.Editor;
        Picker.IsVisible = !model.InTable;
        Actions.IsVisible = model.InTable;
        if (editor.Current.Cell is not { } cell)
        {
            Highlight(1, 1);
            return;
        }
        var table = TableRange.At(editor.Doc, editor.Row);
        PositionLabel.Text = $"표 편집    ·    {table.RowOf(editor.Row) + 1}행 {cell.Column + 1}열";
        var alignment = editor.CurrentAlignment;
        if (alignment == ColumnAlignment.Default) alignment = ColumnAlignment.Left;
        foreach (var button in Alignments.Children.OfType<Button>())
            button.Classes.Set("picked", Equals(button.Tag, alignment));
    }

    internal void FocusFirst() => (Picker.IsVisible ? Sizes.Children[0] : AddAbove).Focus();

    private void Highlight(int row, int column)
    {
        SizeLabel.Text = $"{row}행 × {column}열";
        for (int i = 0; i < Sizes.Children.Count; i++)
            Sizes.Children[i].Classes.Set("picked", i / Sizes.Columns < row && i % Sizes.Columns < column);
    }

    private void ToolsKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Dismiss?.Invoke();
            return;
        }
        if (!Picker.IsVisible || e.Source is not Button button) return;
        int i = Sizes.Children.IndexOf(button);
        if (i < 0) return;
        int target = e.Key switch
        {
            Key.Up => i - Sizes.Columns,
            Key.Down => i + Sizes.Columns,
            Key.Left when i % Sizes.Columns > 0 => i - 1,
            Key.Right when i % Sizes.Columns < Sizes.Columns - 1 => i + 1,
            _ => -1
        };
        if ((uint)target >= (uint)Sizes.Children.Count) return;
        Sizes.Children[target].Focus();
        e.Handled = true;
    }

    private void Run(Action<Editor> action)
    {
        Dismiss?.Invoke();
        model.Edit(() => action(model.Editor));
    }

    private void Change(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: TableAction action }) Run(editor => editor.ChangeTable(action));
    }

    private void Align(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ColumnAlignment alignment }) Run(editor => editor.AlignColumn(alignment));
    }

    private void LeaveTable(object? sender, RoutedEventArgs e) => Run(editor => editor.Enter(after: true));
}
