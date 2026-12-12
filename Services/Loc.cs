namespace LNX.Services;

public static class Loc
{
    public static bool IsEnglish { get; set; }

    public static string T(string ru, string en) => IsEnglish ? en : ru;
}