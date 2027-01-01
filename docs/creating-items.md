# How to create items and plugins

An **item** is one thing on the bar, such as the clock. A **plugin** is a file that adds items without changing DeskBar itself.

## Choose a way

| You want to | Use | You need |
| --- | --- | --- |
| Open a program, folder or web page, or show one line of text from a command | [A command file](#make-a-command-file) | A text editor |
| Have your own look, settings, a panel or live updates | [A C# plugin](#make-a-c-plugin) | The .NET 10 SDK and this repository |
| Add an item for everyone who uses DeskBar | [A built-in item](#make-a-built-in-item) | The same, and a rebuild of DeskBar |

If you are not sure, start with a command file. A C# plugin can become a built-in item later with few changes.

> A plugin runs with the same rights as you. Only install ones you trust.

## Make a command file

1. Open **Settings > Plugins** and select **Open plugins folder**. The folder is `%APPDATA%\DeskBar\Plugins`.
2. Create a file whose name ends in `.bar.json`, for example `freespace.bar.json`.
3. Paste this and save:

```json
{
  "name": "Free space",
  "glyph": "\uEDA2",
  "tooltip": "Free space on drive C. Click to open it.",
  "textCommand": "powershell.exe",
  "textArguments": "-NoProfile -Command \"'{0:0} GB free' -f ((Get-PSDrive C).Free / 1GB)\"",
  "intervalSeconds": 300,
  "command": "C:\\",
  "zone": "right"
}
```

The item appears on the bar about a second later. Save the file again to change it, or delete it to remove the item.

For only a button, leave out the three lines that start with `textCommand`, `textArguments` and `intervalSeconds`.

| Field | What it does | If left out |
| --- | --- | --- |
| `name` | Name in Settings | Required |
| `command` | Program, file, folder or web address to open on click | A click refreshes the text |
| `arguments` | Arguments for `command` | None |
| `textCommand` | Program to run for the text. The first line it prints is shown. | Only the icon is shown |
| `textArguments` | Arguments for `textCommand` | None |
| `intervalSeconds` | Seconds between runs of `textCommand` | 60 |
| `glyph` | Icon, as `\u` and a code from [Segoe Fluent Icons](https://learn.microsoft.com/windows/apps/design/style/segoe-fluent-icons-font) | A command prompt |
| `tooltip` | Text shown when you point at the item | The name |
| `zone` | Where it first appears: `left`, `center` or `right` | `right` |

Good to know:

- You need `command`, `textCommand` or both.
- In JSON, write `\\` for a backslash and `\"` for a quote. Comments with `//` are allowed.
- Variables such as `%USERPROFILE%` work in both commands and their arguments.
- A `textCommand` that takes longer than 15 seconds is stopped.
- The file name identifies the item. If you rename the file, DeskBar treats it as a new item.

More examples are in [plugins/examples](../plugins/examples).

## Make a C# plugin

This example counts the days until a date. It has settings, updates itself and opens a panel.

### 1. Create the project

Create the folder `plugins/DaysUntil` in this repository, with a file `DaysUntil.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <!-- Private=false: DeskBar supplies the SDK at run time, so do not ship a copy -->
    <ProjectReference Include="..\..\src\DeskBar.Sdk\DeskBar.Sdk.csproj" Private="false" />
  </ItemGroup>
</Project>
```

The target framework and lint rules come from `Directory.Build.props`. To include the plugin when you run `./lint.ps1`, add the project to `DeskBar.slnx`.

<details>
<summary>To keep the plugin outside this repository</summary>

Use this project file instead, with the path to your copy of `DeskBar.Sdk.dll`. It is in `dist` after `./build.ps1`.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows10.0.19041.0</TargetFramework>
    <UseWPF>true</UseWPF>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="DeskBar.Sdk" HintPath="C:\path\to\DeskBar\dist\DeskBar.Sdk.dll" Private="false" />
  </ItemGroup>
</Project>
```

</details>

### 2. Write the item

Add `DaysUntilItem.cs`:

```csharp
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DeskBar.Sdk;

namespace DaysUntil;

/// <summary>Counts the days until a date.</summary>
[BarItem("contoso.daysuntil", "Days until", Description = "Counts the days until a date", Glyph = "\uE787")]
public sealed class DaysUntilItem : BarItem
{
    readonly TextBlock _text = Ui.Text("", 12, bold: true);
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    Button? _view;
    string _event = "";
    DateTime? _date;

    // DeskBar builds the options in Settings > Items from this list.
    public override IReadOnlyList<ItemSetting> Settings =>
    [
        new TextSetting("event", "What you are waiting for", "New Year"),
        new TextSetting("date", "Date, as year-month-day", "2030-01-01"),
        new ToggleSetting("name", "Show the name on the bar", true),
    ];

    // Runs once for each display, and again after the user changes a setting.
    public override FrameworkElement CreateView()
    {
        _event = Context.GetString("event", "New Year");
        _date = DateTime.TryParseExact(Context.GetString("date", "2030-01-01").Trim(), "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
        _view = Ui.Button(Ui.Row(7, Ui.Glyph("\uE787"), _text), "Days until", Click);
        _timer.Tick += (_, _) => Update();
        _timer.Start();
        Update();
        return _view;
    }

    void Update()
    {
        if (_date is not { } date) { _text.Text = "Set date"; return; }
        var left = (date - DateTime.Today).Days;
        var days = left == 1 ? "1 day" : $"{left} days";
        _text.Text = Context.GetBool("name", true) ? $"{_event}: {days}" : days;
    }

    void Click()
    {
        if (_date is null) Context.OpenItemSettings();
        else Context.ShowFlyout(_view!, Flyout);
    }

    // Built again each time the panel opens, so it is always up to date.
    FrameworkElement Flyout() => Ui.Column(8,
        Ui.Text(_event, 15, bold: true),
        Ui.Text(_date!.Value.ToString("D", CultureInfo.CurrentCulture), 12, ThemeKeys.SubText),
        Ui.DialogButton("Change", () => { Context.CloseFlyout(); Context.OpenItemSettings(); }));

    // Runs when the item is removed, changed or reloaded.
    public override void Dispose()
    {
        _timer.Stop();
        base.Dispose();
    }
}
```

### 3. Build and install it

```powershell
dotnet build plugins/DaysUntil -c Release
$to = New-Item -ItemType Directory -Force "$env:APPDATA\DeskBar\Plugins\DaysUntil"
Copy-Item plugins/DaysUntil/bin/Release/*/* $to -Recurse -Force
```

The item appears on the bar about a second later, and its options are in **Settings > Items**. Run the same commands after each change. You do not need to restart DeskBar.

To share the plugin, send the `DaysUntil` folder. The other person drops it on **Settings > Plugins**.

### How an item works

DeskBar does these steps for every copy of your item:

1. **Creates it.** `Context` is not ready in the constructor, so do nothing there.
2. **Calls `CreateView`.** Read the settings, start timers and return what to show.
3. **Calls `Dispose`** when the item is removed, changed or reloaded. Stop timers and unsubscribe from events. Then it starts again at step 1 if the item is still on the bar.

There is **one copy for each display**. The Settings window also makes a copy to read `Settings`, and never calls `CreateView` on that one.

### Settings

| Type | What the user sees | Read it with |
| --- | --- | --- |
| `TextSetting(key, label, default)` | A text box that can hold several lines | `Context.GetString(key, default)` |
| `ToggleSetting(key, label, default)` | A switch | `Context.GetBool(key, default)` |
| `ChoiceSetting(key, label, default, options...)` | A list | `Context.GetString(key, default)` |

- **Give the same default in both places.** DeskBar saves a value only after the user changes it.
- **Do not change a key later,** or users lose what they set. The same goes for the texts of a choice.
- To save a value from the item itself, use `Context.Save(key, value)`. This recreates the item on every display, so do not use it for values that change all the time.

### What DeskBar gives you

| To | Use |
| --- | --- |
| Show text or an icon | `Ui.Text`, `Ui.Glyph` |
| Place elements side by side or below each other | `Ui.Row(gap, ...)`, `Ui.Column(gap, ...)` |
| Make something clickable on the bar | `Ui.Button(content, tooltip, click)` |
| Add a button to a panel | `Ui.DialogButton(content, click)` |
| Open or close a panel | `Context.ShowFlyout(anchor, content)`, `Context.CloseFlyout()` |
| Open the item's options | `Context.OpenItemSettings()` |
| Hide the item while it has nothing to show | Set `Visibility` of your view to `Collapsed`. The outline goes too. |

`Ui.Row` and `Ui.Column` replace the margin of every element except the first. To keep a margin, put the element in a `Border`.

Use theme colors, not fixed ones, so the item suits every theme:

```csharp
card.SetResourceReference(Border.BackgroundProperty, ThemeKeys.Card);
```

Any other WPF control works too.

### Share work between displays

With three displays there are three copies of your item. Put slow work in a static class, so it runs once and every copy gets the result. This example shows whether a website answers:

```csharp
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DeskBar.Sdk;

namespace SiteCheck;

/// <summary>Shows whether a website answers.</summary>
[BarItem("contoso.sitecheck", "Site check", Description = "Shows whether a website answers", Glyph = "\uE774")]
public sealed class SiteCheckItem : BarItem
{
    readonly TextBlock _text = Ui.Text("…", 12);
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    bool _disposed;

    public override IReadOnlyList<ItemSetting> Settings =>
        [new TextSetting("address", "Web address", "https://example.com")];

    public override FrameworkElement CreateView()
    {
        _timer.Tick += (_, _) => _ = Refresh();
        _timer.Start();
        _ = Refresh();
        return Ui.Button(Ui.Row(7, Ui.Glyph("\uE774"), _text), "Check the website now", () => _ = Refresh());
    }

    async Task Refresh()
    {
        if (!Uri.TryCreate(Context.GetString("address", "https://example.com").Trim(), UriKind.Absolute, out var address)
            || address.Scheme is not ("http" or "https"))
        {
            _text.Text = "Address?";
            return;
        }
        var up = await SiteService.IsUp(address); // the bar stays responsive while this waits
        if (_disposed) return; // removed in the meantime
        _text.Text = up ? "Up" : "Down";
        _text.SetResourceReference(TextBlock.ForegroundProperty, up ? ThemeKeys.Text : ThemeKeys.Accent);
    }

    public override void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        base.Dispose();
    }
}

/// <summary>Shared by the copies on all displays. Used on the UI thread only, so it needs no locks.</summary>
static class SiteService
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    static readonly Dictionary<Uri, (DateTime Time, Task<bool> Answer)> Recent = [];

    /// <summary>Asks at most once every 30 seconds, however many displays there are.</summary>
    public static Task<bool> IsUp(Uri address)
    {
        if (Recent.TryGetValue(address, out var r) && DateTime.UtcNow - r.Time < TimeSpan.FromSeconds(30)) return r.Answer;
        var answer = Ask(address);
        Recent[address] = (DateTime.UtcNow, answer);
        return answer;
    }

    static async Task<bool> Ask(Uri address)
    {
        try
        {
            using var response = await Http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead);
            return response.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }
    }
}
```

If the copies also share something the user changes, such as a running timer, see [FocusTimer](../plugins/FocusTimer/FocusTimerItem.cs). It uses a static event to update every display.

### Rules to follow

- **Never block.** Everything runs on the UI thread, so a slow call freezes the whole bar. Use `await`, or `Task.Run` for heavy work, and set a time limit on anything that uses the network.
- **Clean up in `Dispose`.** A timer or static event that you leave behind keeps old copies running.
- **Check that you are still there after an `await`,** as `_disposed` does above.
- **Choose a unique id,** such as `yourname.itemname`, and never change it. The user's settings are saved under it.
- **Do not ship `DeskBar.Sdk.dll`.** If the plugin uses NuGet packages, add `<EnableDynamicLoading>true</EnableDynamicLoading>` to a `PropertyGroup` and copy the whole build output, as in step 3.

## Make a built-in item

Write the same class, with these differences:

1. Put the file in `src/DeskBar/Items`, with `namespace DeskBar.Items;`. You do not need a project file or `using DeskBar.Sdk;`.
2. Use a short id, such as `daysuntil`.
3. Exit DeskBar if it runs from `dist`, then run `./build.ps1` and start `./dist/DeskBar.exe`.
4. Add the item in **Settings > Items**. Built-in items do not appear on the bar by themselves.
5. Run `./lint.ps1`, and add the item to the list in the [README](../README.md#items).

Built-in items can also use DeskBar's own classes:

| To | Use |
| --- | --- |
| Show a Windows notification | `Alerts.Show(title, text, click)` |
| Open a program, file or web address | `Shell.Open(target, args)` |
| Write to the log | `Log.Write(message, exception)` |

Good ones to learn from, in `src/DeskBar/Items`: `CapsLock.cs` is the simplest, and `Weather.cs` has a panel and a shared service.

## If it does not work

Look in **Settings > Plugins** first. It lists each file with the items found in it, or the error.

| What you see | What to do |
| --- | --- |
| The file is not in the list | The name must end in `.dll` or `.bar.json`, and a DLL must use `DeskBar.Sdk`. Select **Reload**. |
| "No items found" | The class needs the `[BarItem]` attribute, must derive from `BarItem` and must not be abstract. |
| "Id already in use" | Change the id, or remove the other copy of the plugin. |
| An error about JSON | Check for single backslashes, missing commas and missing quotes. |
| A warning triangle on the bar | `CreateView` failed. Point at the triangle to see why. |
| The text says "error" | `textCommand` could not start. Run it in a terminal to check it. |
| The plugin is listed but not on the bar | DeskBar adds a new plugin by itself only once. Add it again in **Settings > Items**, or look behind the **⋯** button. |

Details of every error are in `%APPDATA%\DeskBar\deskbar.log`.

To test without touching your own settings, exit DeskBar and start it with a different folder. Plugins are then read from the `Plugins` folder inside it:

```powershell
$env:DESKBAR_HOME = "$env:TEMP\DeskBarTest"
./dist/DeskBar.exe
```

The setting lasts until you close that terminal.
