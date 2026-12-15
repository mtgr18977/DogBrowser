using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using DogBrowser.Core.Trails;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DogBrowser.App.ViewModels;

/// <summary>One row of the sidebar tree. Mirrors a <see cref="TrailNode"/>.</summary>
public sealed partial class TrailNodeViewModel : INotifyPropertyChanged
{
    private string _title = "";
    private string _glyph = "";
    private ImageSource? _favicon;
    private bool _isExpanded;
    private string? _faviconUrl;

    public TrailNodeViewModel(TrailNode node, bool expanded)
    {
        Id = node.Id;
        _isExpanded = expanded;
        Update(node);
    }

    public long Id { get; }

    public NodeKind Kind { get; private set; }

    public ObservableCollection<TrailNodeViewModel> Children { get; } = new();

    public string Title
    {
        get => _title;
        private set => Set(ref _title, value);
    }

    /// <summary>Shown when there is no favicon: an emoji, or a symbol for the node kind.</summary>
    public string Glyph
    {
        get => _glyph;
        private set => Set(ref _glyph, value);
    }

    public ImageSource? Favicon
    {
        get => _favicon;
        private set
        {
            if (Set(ref _favicon, value))
            {
                OnPropertyChanged(nameof(FaviconVisibility));
                OnPropertyChanged(nameof(GlyphVisibility));
            }
        }
    }

    public Microsoft.UI.Xaml.Visibility FaviconVisibility =>
        _favicon is null ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;

    public Microsoft.UI.Xaml.Visibility GlyphVisibility =>
        _favicon is null ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    public Windows.UI.Text.FontWeight Weight => Kind == NodeKind.Page && !_isCurrent
        ? Microsoft.UI.Text.FontWeights.Normal
        : Microsoft.UI.Text.FontWeights.SemiBold;

    private bool _isCurrent;

    /// <summary>The page shown on the right. Marked on the row itself, whatever the tree's selection.</summary>
    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            if (Set(ref _isCurrent, value))
            {
                OnPropertyChanged(nameof(RowBackground));
                OnPropertyChanged(nameof(Weight));
            }
        }
    }

    /// <summary>The theme's selection color (recolored live by ThemeService) for the current page.</summary>
    public Brush? RowBackground => _isCurrent
        ? Microsoft.UI.Xaml.Application.Current.Resources["DogSelectedBrush"] as Brush
        : null;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (Set(ref _isExpanded, value))
                ExpandedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? ExpandedChanged;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Update(TrailNode node)
    {
        Kind = node.Kind;
        Title = node.Kind == NodeKind.Page
            ? (string.IsNullOrWhiteSpace(node.Title) ? node.Url ?? "" : node.Title)
            : node.Title;
        Glyph = node.Emoji ?? node.Kind switch
        {
            NodeKind.Trailhead => "🐾",
            NodeKind.Folder => "📁",
            _ => "",
        };
        if (node.Emoji is null && node.FaviconUrl != _faviconUrl)
        {
            _faviconUrl = node.FaviconUrl;
            Favicon = Uri.TryCreate(node.FaviconUrl, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
                ? new BitmapImage(uri) { DecodePixelWidth = 16, DecodePixelHeight = 16 }
                : null;
        }
        else if (node.Emoji is not null)
        {
            Favicon = null;
        }
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
