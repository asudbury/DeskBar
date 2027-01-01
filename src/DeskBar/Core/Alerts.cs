namespace DeskBar.Core;

/// <summary>Windows notifications. They follow Do Not Disturb and the DeskBar entry in Windows notification settings.</summary>
static class Alerts
{
    /// <summary>Title, text and what a click does. Set at startup.</summary>
    public static Action<string, string, Action?>? Sink { get; set; }

    public static void Show(string title, string text, Action? click = null) => Sink?.Invoke(Short(title, 63), Short(text, 255), click);

    // Windows refuses longer texts.
    static string Short(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
