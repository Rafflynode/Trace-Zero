using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LNX.Models;

public class DataUsageAppItem : INotifyPropertyChanged
{
    private bool _isSelected;

    public required int AppId { get; init; }
    public required string AppName { get; init; }
    public required string FullPath { get; init; }
    public required long BytesSent { get; init; }
    public required long BytesReceived { get; init; }

    public string UsageText => FormatBytes(BytesSent + BytesReceived);
    public string DetailsText => $"↑ {FormatBytes(BytesSent)}   ↓ {FormatBytes(BytesReceived)}";

    public bool IsSelected
    {
        get => _isSelected;
        set { _isSelected = value; OnPropertyChanged(); }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024)
            return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
        if (bytes >= 1024L * 1024)
            return $"{bytes / (1024.0 * 1024):F1} MB";
        if (bytes >= 1024L)
            return $"{bytes / 1024.0:F0} KB";
        return $"{bytes} B";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
