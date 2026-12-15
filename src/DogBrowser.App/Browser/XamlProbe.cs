using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml.Markup;

namespace DogBrowser.App.Browser;

/// <summary>
/// Diagnostics for the CI smoke test: when the main window's XAML fails to load,
/// XamlParseException says nothing useful, but XamlReader reports line and position.
/// This loads the window's markup (with bindings and handlers stripped) and a few
/// single-element snippets, and reports which ones fail and why.
/// </summary>
internal static partial class XamlProbe
{
    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    private static readonly (string Name, string Xaml)[] Snippets =
    [
        ("CaptionTextBlockStyle", $"<TextBlock {Ns} Style=\"{{ThemeResource CaptionTextBlockStyle}}\" />"),
        ("DividerStrokeColorDefaultBrush", $"<Rectangle {Ns} Fill=\"{{ThemeResource DividerStrokeColorDefaultBrush}}\" />"),
        ("AutoSuggestBox QueryIcon", $"<AutoSuggestBox {Ns} QueryIcon=\"Find\" PlaceholderText=\"x\" />"),
        ("MenuFlyout", $"<Button {Ns}><Button.Flyout><MenuFlyout Placement=\"TopEdgeAlignedRight\"><ToggleMenuFlyoutItem Text=\"x\" /><MenuFlyoutSeparator /><MenuFlyoutItem Text=\"y\" /></MenuFlyout></Button.Flyout></Button>"),
        ("TreeView", $"<TreeView {Ns} SelectionMode=\"Single\" CanDragItems=\"True\" CanReorderItems=\"True\" AllowDrop=\"True\" />"),
        ("FontIcon", $"<FontIcon {Ns} Glyph=\"&#xE710;\" FontSize=\"14\" />"),
        ("ColumnDefinition", $"<Grid {Ns}><Grid.ColumnDefinitions><ColumnDefinition Width=\"300\" MinWidth=\"200\" MaxWidth=\"520\" /><ColumnDefinition Width=\"Auto\" /></Grid.ColumnDefinitions></Grid>"),
        ("Grid spacing", $"<Grid {Ns} Padding=\"8,8,4,8\" RowSpacing=\"8\" ColumnSpacing=\"4\" />"),
        ("MicaBackdrop", $"<MicaBackdrop {Ns} />"),
        ("TreeViewItem template", $"<TreeView {Ns}><TreeView.ItemTemplate><DataTemplate><TreeViewItem ToolTipService.ToolTip=\"x\"><StackPanel Orientation=\"Horizontal\" Spacing=\"8\"><Image Width=\"16\" Height=\"16\" /><TextBlock Width=\"16\" TextAlignment=\"Center\" /><TextBlock TextTrimming=\"CharacterEllipsis\" MaxWidth=\"230\" /></StackPanel></TreeViewItem></DataTemplate></TreeView.ItemTemplate></TreeView>"),
    ];

    /// <summary>
    /// Runs every probe, appending each result to <paramref name="file"/> before the next one,
    /// so a probe that crashes the process still leaves the earlier results and its own name.
    /// </summary>
    public static void Run(string file)
    {
        File.AppendAllText(file, "\n--- XAML probe ---\n");
        foreach (var (name, xaml) in Snippets.Append(("MainWindow (stripped)", StrippedMainWindow())))
        {
            File.AppendAllText(file, "...  " + name + "\n");
            string line;
            try
            {
                XamlReader.Load(xaml);
                line = "ok   " + name;
            }
            catch (Exception ex)
            {
                line = "FAIL " + name + ": " + ex.Message.Replace("\r", " ").Replace("\n", " ");
            }
            File.AppendAllText(file, line + "\n");
        }
    }

    private static string StrippedMainWindow()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("DogBrowser.MainWindow.xaml");
        if (stream is null)
            return $"<TextBlock {Ns} Text=\"MainWindow.xaml not embedded\" />";
        var xaml = new StreamReader(stream).ReadToEnd();
        var start = xaml.IndexOf("<Grid x:Name=\"RootGrid\"", StringComparison.Ordinal);
        var end = xaml.LastIndexOf("</Grid>", StringComparison.Ordinal) + "</Grid>".Length;
        var grid = xaml[start..end];
        grid = Binding().Replace(grid, "");
        grid = Handler().Replace(grid, "");
        grid = grid.Replace(" x:DataType=\"vm:TrailNodeViewModel\"", "");
        return grid.Replace("<Grid x:Name=\"RootGrid\"", $"<Grid {Ns} x:Name=\"RootGrid\"");
    }

    [GeneratedRegex("\\s+[\\w.:]+=\"\\{x:Bind[^\"]*\"")]
    private static partial Regex Binding();

    [GeneratedRegex("\\s+(QuerySubmitted|KeyDown|ItemInvoked|DragItemsCompleted|ContextRequested|Click|PointerPressed|PointerMoved|PointerReleased|PointerEntered|PointerExited)=\"[^\"]*\"")]
    private static partial Regex Handler();
}
