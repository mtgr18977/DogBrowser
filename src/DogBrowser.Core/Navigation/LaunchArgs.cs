using System.Text;

namespace DogBrowser.Core.Navigation;

/// <summary>
/// Reads the address Windows hands Dog on the command line once it is the default browser:
/// a web link (DogBrowser.exe "https://…") or a local page (DogBrowser.exe "C:\…\a.html").
/// </summary>
public static class LaunchArgs
{
    /// <summary>The file types the installer and "Tornar padrão" associate with Dog.</summary>
    public static readonly string[] PageExtensions = [".htm", ".html", ".shtml", ".xht", ".xhtml"];

    /// <summary>
    /// Splits a command line the way Windows does for simple cases: spaces separate arguments,
    /// double quotes group them ("C:\Minhas Páginas\a.html" stays one argument).
    /// </summary>
    public static IReadOnlyList<string> Split(string? commandLine)
    {
        var args = new List<string>();
        if (string.IsNullOrWhiteSpace(commandLine))
            return args;
        var current = new StringBuilder();
        var quoted = false;
        var any = false;
        foreach (var c in commandLine)
        {
            if (c == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (any)
                    args.Add(current.ToString());
                current.Clear();
                any = false;
            }
            else
            {
                current.Append(c);
                any = true;
            }
        }
        if (any)
            args.Add(current.ToString());
        return args;
    }

    /// <summary>
    /// The first argument Dog should open: an http(s) link, or a page file on a local drive.
    /// Network paths (\\server\share) are ignored, so a link to one never makes Windows send
    /// the user's credentials to that server. <paramref name="fileExists"/> is injectable for tests.
    /// </summary>
    public static string? UrlFrom(IEnumerable<string> args, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        foreach (var raw in args)
        {
            var a = raw.Trim().Trim('"');
            if (a.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                a.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return a;
            if (IsLocalPage(a) && fileExists(a))
                return new Uri(a).AbsoluteUri;
        }
        return null;
    }

    private static bool IsLocalPage(string path) =>
        path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/' &&
        PageExtensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));
}
