using DogBrowser.Core.Navigation;

namespace DogBrowser.Core.Tests;

public class LaunchArgsTests
{
    [Fact]
    public void Quoted_paths_with_spaces_stay_one_argument()
    {
        var args = LaunchArgs.Split("\"C:\\Program Files\\Dog\\DogBrowser.exe\" \"C:\\Minhas Páginas\\a b.html\" --x");
        Assert.Equal(["C:\\Program Files\\Dog\\DogBrowser.exe", "C:\\Minhas Páginas\\a b.html", "--x"], args);
    }

    [Fact]
    public void Empty_command_line_has_no_arguments()
    {
        Assert.Empty(LaunchArgs.Split(null));
        Assert.Empty(LaunchArgs.Split("   "));
    }

    [Fact]
    public void Web_links_are_opened()
    {
        Assert.Equal("https://example.com/a?b=1", LaunchArgs.UrlFrom(["--profile", "x", "https://example.com/a?b=1"]));
        Assert.Equal("http://example.com", LaunchArgs.UrlFrom(["\"http://example.com\""]));
    }

    [Fact]
    public void Local_page_files_become_file_urls()
    {
        var url = LaunchArgs.UrlFrom(["C:\\Minhas Páginas\\a b.HTML"], _ => true);
        Assert.NotNull(url);
        Assert.StartsWith("file:///C:/", url);
    }

    [Theory]
    [InlineData("C:\\x\\missing.html", false)]
    [InlineData("\\\\server\\share\\a.html", true)]
    [InlineData("C:\\x\\notes.txt", true)]
    [InlineData("javascript:alert(1)", true)]
    [InlineData("file:///C:/x/a.html", true)]
    public void Other_arguments_are_ignored(string arg, bool exists) =>
        Assert.Null(LaunchArgs.UrlFrom([arg], _ => exists));
}
