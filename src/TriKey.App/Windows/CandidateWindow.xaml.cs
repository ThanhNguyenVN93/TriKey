using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using TriKey.App.Native;
using TriKey.App.Services;
using TriKey.Core;

namespace TriKey.App.Windows;

public partial class CandidateWindow : Window
{
    private const double CellWidth = 84;
    private readonly ImeController _ime;
    private bool _expanded;

    public CandidateWindow(ImeController ime)
    {
        _ime = ime;
        InitializeComponent();
        SourceInitialized += (_, _) => NativeMethods.MakeNoActivate(this);
        SizeChanged += (_, _) => Reposition();
        _ime.CandidatesChanged += Show;
        _ime.CaretUpdated += Reposition;
    }

    private void Show(EngineResult? result)
    {
        if (result is null)
        {
            Hide();
            return;
        }

        _expanded = result.PageSize == 45;
        PreeditText.Text = result.Preedit;
        CandidateList.Items.Clear();
        // 9 columns x 5 rows when expanded, one row otherwise.
        CandidateList.MaxWidth = _expanded ? CellWidth * 9 : double.PositiveInfinity;
        CandidateList.Width = _expanded ? CellWidth * 9 : double.NaN;

        for (var i = 0; i < result.Candidates.Count; i++)
        {
            var item = result.Candidates[i];
            var index = result.PageIndex * result.PageSize + i;
            var label = (!_expanded || i < 9 ? $"{i + 1}. " : "") + item.Text + (item.IsPinned ? " 📌" : "");
            var button = new Button
            {
                Content = new TextBlock { Text = label, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis },
                ToolTip = item.Text,
                Margin = new Thickness(1),
                Width = _expanded ? CellWidth - 2 : double.NaN,
            };
            button.SetResourceReference(ForegroundProperty, i == 0 ? "AccentBrush" : "TextBrush");
            button.Click += (_, _) => _ime.SelectCandidate(index);

            var pin = new MenuItem { Header = _ime.T("zh.pin") };
            pin.Click += (_, _) => _ime.PinCandidate(item, _expanded);
            var delete = new MenuItem { Header = _ime.T("zh.delete") };
            delete.Click += (_, _) => _ime.DeleteCandidate(item, _expanded);
            button.ContextMenu = new ContextMenu { Items = { pin, delete } };
            CandidateList.Items.Add(button);
        }

        var pages = Math.Max(1, (int)Math.Ceiling(result.TotalCandidates / (double)Math.Max(1, result.PageSize)));
        PageText.Text = $"{result.PageIndex + 1}/{pages}";
        ExpandButton.Content = _expanded ? "▲ Thu gọn" : "▼ Mở rộng (9x5)";

        if (!IsVisible) Show();
        UpdateLayout();
        Reposition();
    }

    private void Reposition()
    {
        if (!IsVisible) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        var caret = _ime.GetCaretScreenPoint();
        // Size doesn't depend on position, so read it without moving the window first
        // (moving twice per update caused a visible jump/flash while typing).
        if (!NativeMethods.GetWindowRect(hwnd, out var r)) return;
        var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)caret.X, (int)caret.Y)).WorkingArea;
        int width = r.Right - r.Left, height = r.Bottom - r.Top;
        var x = Compat.Clamp((int)caret.X, area.Left, Math.Max(area.Left, area.Right - width));
        var y = (int)caret.Y + height > area.Bottom ? (int)caret.Y - height - 32 : (int)caret.Y;
        // Work in physical pixels so mixed-DPI monitors place the window correctly.
        Move(hwnd, x, Compat.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - height)));
    }

    private static void Move(IntPtr hwnd, int x, int y) => NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0,
        NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

    private void OnExpand(object sender, RoutedEventArgs e) => _ime.SetExpanded(!_expanded);

    private void OnPrevious(object sender, RoutedEventArgs e) => _ime.ChangePage(-1);

    private void OnNext(object sender, RoutedEventArgs e) => _ime.ChangePage(1);
}
