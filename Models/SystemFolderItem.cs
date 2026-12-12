using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LNX.Models;

public enum SystemFolderKind
{
    Prefetch,
    Recent,
    CrashDumps,
    Downloads,
    Temp,
    ReportArchive
}

public class SystemFolderItem : INotifyPropertyChanged
{
    private bool _isSelected;
    private string _title = "";
    private string _statusText = "";

    public required SystemFolderKind Kind { get; init; }
    public required string PathText { get; init; }
    public bool RequiresAdmin { get; init; }

    public bool IsSelected
    {
        get => _isSelected;
        set { _isSelected = value; OnPropertyChanged(); }
    }

    public string Title
    {
        get => _title;
        set { _title = value; OnPropertyChanged(); }
    }

    public string StatusText
    {
        get => _statusText;
        set { _statusText = value; OnPropertyChanged(); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}