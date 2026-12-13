using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;

namespace LNX.Models;

public enum CleanupCategory
{
    ExecutedProgramsList,
    Shellbags,
    Recent,
    Prefetch,
    BrowserHistory,
    FullBrowserClear,
    LastActivityView,
    CliAndRunHistory,
    Notifications,
    WindowsTimeline,
    DnsCache,
    UsnJournal,
    ShadowCopies,
    RecycleBin,
    Srum
}

public enum BrowserHistoryMode
{
    All,
    HistoryOnly,
    DownloadsOnly
}

public class CleanupOption : INotifyPropertyChanged
{
    private bool _isEnabled;
    private string _title = "";
    private string _description = "";
    private string _statusText = "";
    private string _modifierTooltip = "";
    private string _iconGlyph = "\uE74D";
    private Brush _modifierBrush = Brushes.LimeGreen;

    public required CleanupCategory Category { get; init; }
    public bool RequiresAdmin { get; init; }

    public string Title
    {
        get => _title;
        set { _title = value; OnPropertyChanged(); }
    }

    public string Description
    {
        get => _description;
        set { _description = value; OnPropertyChanged(); }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled != value)
            {
                _isEnabled = value;
                OnPropertyChanged();
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        set { _statusText = value; OnPropertyChanged(); }
    }

    public Brush ModifierBrush
    {
        get => _modifierBrush;
        set { _modifierBrush = value; OnPropertyChanged(); }
    }

    public string ModifierTooltip
    {
        get => _modifierTooltip;
        set { _modifierTooltip = value; OnPropertyChanged(); }
    }

    public string IconGlyph
    {
        get => _iconGlyph;
        set { _iconGlyph = value; OnPropertyChanged(); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}