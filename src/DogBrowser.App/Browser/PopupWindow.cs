using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Windows.Graphics;

namespace DogBrowser.App.Browser;

/// <summary>
/// A temporary window outside the tree for sign-in and payment popups. It keeps
/// window.opener, so OAuth flows (Google, Claude, Fastmail) can hand the result back,
/// and it closes itself when the page calls window.close().
/// </summary>
public sealed class PopupWindow : Window
{
    private readonly WebView2 _view = new();

    public PopupWindow(CoreWebView2WindowFeatures? features)
    {
        Content = _view;
        Title = "Dog Browser";
        var width = features is { HasSize: true } ? (int)features.Width : 520;
        var height = features is { HasSize: true } ? (int)features.Height : 680;
        AppWindow.Resize(new SizeInt32(Math.Clamp(width, 320, 1600), Math.Clamp(height, 320, 1200)));
        if (features is { HasPosition: true })
            AppWindow.Move(new PointInt32((int)features.Left, (int)features.Top));
        AppWindow.SetIcon("Assets/DogBrowser.ico");
    }

    public async Task<CoreWebView2> InitializeAsync(CoreWebView2Environment env)
    {
        await _view.EnsureCoreWebView2Async(env);
        var core = _view.CoreWebView2;
        core.DocumentTitleChanged += (_, _) => Title = core.DocumentTitle;
        core.WindowCloseRequested += (_, _) => Close();
        Closed += (_, _) => _view.Close();
        return core;
    }
}
