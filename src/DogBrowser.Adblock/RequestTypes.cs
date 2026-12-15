namespace DogBrowser.Adblock;

/// <summary>Maps browser resource kinds to adblock-rust request type names.</summary>
public static class RequestTypes
{
    /// <summary>
    /// Maps a WebView2 <c>CoreWebView2WebResourceContext</c> name (e.g. "Script", "XmlHttpRequest")
    /// to the type name the filter engine expects. Unknown kinds map to "other".
    /// </summary>
    public static string FromWebView2Context(string context) => context switch
    {
        "Document" => "document",
        "Stylesheet" => "stylesheet",
        "Image" => "image",
        "Media" => "media",
        "Font" => "font",
        "Script" => "script",
        "XmlHttpRequest" or "Fetch" or "EventSource" => "xmlhttprequest",
        "Websocket" => "websocket",
        "Ping" or "CspViolationReport" => "ping",
        "Manifest" or "TextTrack" or "SignedExchange" or "Other" => "other",
        _ => "other",
    };
}
