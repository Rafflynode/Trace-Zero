using System.Windows.Media;

using Brush = System.Windows.Media.Brush;

namespace LNX.Models;

public class DriveItem
{
    public required char DriveLetter { get; init; }
    public required string VolumeLabel { get; init; }
    public required string DriveTypeText { get; init; }
    public required string SizeText { get; init; }
    public required bool IsHidden { get; init; }
    public required bool IsSystemDrive { get; init; }
    public required string StatusText { get; init; }
    public required Brush StatusBrush { get; init; }
    public required string ActionButtonText { get; init; }
    public bool CanToggle => !IsSystemDrive;
}