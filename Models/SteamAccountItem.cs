using System.Windows.Media;

namespace LNX.Models;

public class SteamAccountItem
{
    public required string SteamId64 { get; init; }
    public required string AccountName { get; init; }
    public required string PersonaName { get; init; }
    public required string Initials { get; init; }
    public ImageSource? Avatar { get; set; }
    public bool HasAvatar => Avatar != null;
}