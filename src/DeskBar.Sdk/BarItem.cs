using System.Windows;

namespace DeskBar.Sdk;

/// <summary>The part of the bar an item is in.</summary>
public enum BarZone { Left, Center, Right }

/// <summary>Marks a <see cref="BarItem"/> so DeskBar can discover it.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class BarItemAttribute(string id, string name) : Attribute
{
    /// <summary>Unique, stable id, for example "contoso.weather". Saved in the user's config.</summary>
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Description { get; init; } = "";
    /// <summary>A Segoe Fluent Icons character shown in the item gallery.</summary>
    public string Glyph { get; init; } = "\uEA86";
    public BarZone Zone { get; init; } = BarZone.Right;
}

/// <summary>What DeskBar gives to an item. One context exists per item, per display.</summary>
public interface IBarContext
{
    /// <summary>Handle of the monitor (HMONITOR) this copy of the item is on.</summary>
    IntPtr Monitor { get; }

    /// <summary>An option the user set, or the fallback. Use the same fallback as the default in <see cref="BarItem.Settings"/>.</summary>
    string GetString(string key, string fallback = "");
    bool GetBool(string key, bool fallback = false);

    /// <summary>Saves a value and refreshes this item on every display.</summary>
    void Save(string key, string value);

    /// <summary>Opens a themed flyout next to <paramref name="anchor"/>; closes it if it is already open there.</summary>
    void ShowFlyout(FrameworkElement anchor, Func<FrameworkElement> content);
    /// <summary>Closes this bar's flyout, if one is open.</summary>
    void CloseFlyout();
    /// <summary>Opens the settings window.</summary>
    void OpenSettings();
    /// <summary>Opens the settings window at this item's options.</summary>
    void OpenItemSettings();
}

/// <summary>
/// Base class for everything on the bar. DeskBar creates one instance per display, on the UI thread,
/// and disposes it when the item is removed, reconfigured or reloaded.
/// </summary>
public abstract class BarItem : IDisposable
{
    /// <summary>The bar this copy is on. Not yet set in the constructor; use it from <see cref="CreateView"/> on.</summary>
    protected IBarContext Context { get; private set; } = null!;

    // Called by DeskBar between the constructor and CreateView.
    internal void Attach(IBarContext context) => Context = context;

    /// <summary>Options the user can change. DeskBar builds the settings UI from this list.</summary>
    public virtual IReadOnlyList<ItemSetting> Settings => [];

    /// <summary>Builds the element shown on the bar. Read settings here: it runs again after each change.</summary>
    public abstract FrameworkElement CreateView();

    /// <summary>Stop timers and unsubscribe from events here.</summary>
    public virtual void Dispose() => GC.SuppressFinalize(this);
}

/// <summary>An option in the settings window. Key is saved in the config, so keep it the same.</summary>
public abstract record ItemSetting(string Key, string Label);
/// <summary>A switch. Read it with <see cref="IBarContext.GetBool"/>.</summary>
public sealed record ToggleSetting(string Key, string Label, bool Default) : ItemSetting(Key, Label);
/// <summary>A text box that takes several lines.</summary>
public sealed record TextSetting(string Key, string Label, string Default) : ItemSetting(Key, Label);
/// <summary>A drop-down list. The chosen text itself is saved, so changing the wording resets the choice.</summary>
public sealed record ChoiceSetting(string Key, string Label, string Default, params string[] Options) : ItemSetting(Key, Label);
