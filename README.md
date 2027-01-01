# DeskBar

A modern, modular toolbar for Windows 11 that can sit on every display. Built with C# and XAML (WPF) on .NET 10.

![DeskBar showing the next meeting, notes, weather, CPU and memory, Caps Lock, the clock, settings and exit](docs/images/bar.png)

DeskBar runs next to the Windows taskbar. It replaces nothing in Windows and does not need administrator rights.

## What it does

- **Every display, your way.** Turn the bar on or off per display, choose top or bottom for each one, and choose which displays each item appears on.
- **Plug-and-play items.** Drop a file into the plugins folder and the item appears on the bar. No restart.
- **Made to look at.** Ten themes, accent colors, acrylic blur, and three shapes: full width, floating or dock.
- **Stays out of the way.** It can reserve its own space, hide itself, and step aside for full-screen apps.

## Items

These four are on the bar when you first start:

| Item | What it shows |
| --- | --- |
| Clock | Time and date, with a calendar |
| Weather | Temperature, conditions, high and low, and wind, with a five-day forecast. Click it to set your city. |
| Performance monitor | CPU and memory, with charts. Click it to see network speed too. |
| Caps Lock | Says "Caps Lock ON" or "Caps Lock Off", and lights up while on. Click to switch it. Num Lock is optional. |

Add more in **Settings > Items**: app launcher, open windows, next meeting, clipboard history, quick notes, Claude usage, mic mute, keep awake, Slack, Microsoft Teams, now playing, volume, disk space, battery, search, show desktop, screenshot, power, exit and separators.

![The panels that open from the weather, the clock and quick notes](docs/images/panels.png)

To make the text and icons larger, use **Settings > Appearance > Font size**. The bar grows to fit.

When there are more items than fit, the **⋯** button shows the rest. Items nearest the middle of the bar go there first, so keep the ones you need most at the edges.

To hide an item and keep its settings, use its switch in **Settings > Items**. The outline around items is in **Settings > Appearance**.

**Quick notes** is a list for notes and to-dos. Click it, type and press Enter. Tick a note when it is done, or click its text to change it.

**Mic mute** mutes every connected microphone with one click, not only the one Windows uses by default. Red means muted. "Live" means an app is recording; point at it to see which. Closing DeskBar leaves the microphones as they are.

**Keep awake** stops the PC from going to sleep by itself, for 30 minutes, 1 hour, 2 hours, until 17:00 or until you turn it off. You can change the 17:00 in the item's settings. The screen stays on too, unless you change that there. Closing the lid or choosing Sleep still works, and your organization's policies may still lock the PC. It turns off when you close DeskBar or take the item off the bar.

**Slack** and **Microsoft Teams** count the notifications waiting in Windows, and clicking opens the app and clears the count. This is not the same as unread messages: muted channels, and apps whose Windows notifications are off, do not count.

**Claude usage** shows your 5-hour and weekly plan limits. It needs [Claude Code](https://code.claude.com), signed in with a Claude plan. Click it for reset times, your pace and an estimated API cost.

**Next meeting** needs a calendar link (iCal or .ics). In Google Calendar it is under the calendar's settings, as "Secret address in iCal format". In Outlook on the web, publish the calendar under **Settings > Calendar > Shared calendars** and copy the ICS link.

**Exit DeskBar** is an X that closes the bar on every display. It asks first.

**Keyboard shortcuts** work in any app, even when the bar is hidden: `Ctrl+Shift+Alt+M` mutes or unmutes every microphone, and `Ctrl+Shift+Alt+N` opens your quick notes. Change them or turn them off in **Settings > Shortcuts**.

**Alerts** are Windows notifications, so Do Not Disturb silences them. Next meeting tells you 5 minutes before a meeting starts; click the alert to join. Claude usage tells you when a limit passes 80% and 95%. Change or turn off either in the item's settings.

To arrange the bar, drag items in **Settings > Items**, or right-click an item on the bar.

![Settings, Items: each item has buttons for the displays it is on, a switch, options and remove](docs/images/settings-items.png)

Choose a theme, an accent color and the size in **Settings > Appearance**:

![Settings, Appearance: ten themes, accent colors and sliders for size and opacity](docs/images/settings-appearance.png)

## Get started

You need Windows 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
./build.ps1          # creates dist\DeskBar.exe
./dist/DeskBar.exe
```

Use `./build.ps1 -SelfContained` for a copy that runs on PCs without .NET.

> **Smart App Control:** DeskBar is not code-signed. If Smart App Control is on, Windows blocks it with "An Application Control policy has blocked this file". Signing the app with a trusted certificate solves this.

## Make your own item

**[How to create items and plugins](docs/creating-items.md)** is the step-by-step guide. In short:

Plugins go in `%APPDATA%\DeskBar\Plugins`. You can also drop them on **Settings > Plugins**.

A plugin runs with the same rights as you, so only add ones you trust.

### Without code

Save this as `downloads.bar.json` in the plugins folder:

```json
{
  "name": "Downloads",
  "glyph": "\uE896",
  "command": "%USERPROFILE%\\Downloads",
  "zone": "left"
}
```

To show live text, use `textCommand`, `textArguments` and `intervalSeconds`. The first line the program prints appears on the bar. See [uptime.bar.json](plugins/examples/uptime.bar.json).

### In C#

Create a class library that references `DeskBar.Sdk`, then add a class:

```csharp
[BarItem("contoso.hello", "Hello", Glyph = "\uE76E")]
public sealed class HelloItem : BarItem
{
    public override IReadOnlyList<ItemSetting> Settings =>
        [new TextSetting("name", "Your name", "world")];

    public override FrameworkElement CreateView() =>
        Ui.Button($"Hello {Context.GetString("name", "world")}", "Say hello", () => { });
}
```

DeskBar builds the settings screen from `Settings` and creates one copy of the item per display. [FocusTimer](plugins/FocusTimer) is a complete example.

## Development

| Command | What it does |
| --- | --- |
| `./lint.ps1` | Checks formatting, code style and .NET analyzers. Any warning fails. |
| `./lint.ps1 -Fix` | Repairs what can be repaired automatically |
| `./build.ps1` | Publishes the app and sample plugins to `dist` |

Lint rules are in [.editorconfig](.editorconfig). CI runs the linter, publishes the app, then drives the real app with [UI tests](tools/ui-test.ps1).

| Folder | Contents |
| --- | --- |
| `src/DeskBar` | The app: bar, settings and built-in items |
| `src/DeskBar.Sdk` | What plugins reference |
| `plugins` | Sample plugins |
| `docs` | The guide to creating items and plugins |

### How the code fits together

1. `App` starts once and calls `Host.Start`.
2. `Host` holds what is shared: the settings (`ConfigStore`), the kinds of items (`PluginManager`) and one `BarWindow` for each display.
3. Each `BarWindow` creates its own copy of every item. An item is a class that derives from `BarItem`, has a `[BarItem]` attribute and builds its view in `CreateView`.
4. Copies of an item share one service, such as `WeatherService` or `Microphone`, so three displays still make one request.
5. The settings pages change `Host.Config` through the classes in `ViewModels.cs`, then call `Host` to update the bars.

| To change | Look in |
| --- | --- |
| An item, or to add one | `src/DeskBar/Items`. A new class with the attribute is found by itself. See the [guide](docs/creating-items.md#make-a-built-in-item). |
| Where the bar sits, auto-hide, the right-click menu | `BarWindow.xaml.cs` |
| What goes behind the **⋯** button | `ZonePanel.cs` |
| The panels that open from an item | `FlyoutWindow.cs` |
| A saved setting | `Core/Config.cs`, then its page in `Settings` |
| Keyboard shortcuts | `Core/Shortcuts.cs` |
| Colors | `Core/Theme.cs`; the shapes of controls are in `Themes/Styles.xaml` |

Everything runs on the UI thread, except where a comment says otherwise. Slow work goes through `Task.Run`.

Settings and the log are in `%APPDATA%\DeskBar`.

The version is set in [Directory.Build.props](Directory.Build.props). DeskBar shows it at the bottom left of Settings and when you point at the tray icon.

## Privacy

DeskBar has no telemetry. The weather item sends the city you enter to [Open-Meteo](https://open-meteo.com), and nothing until you enter one.

The next meeting item only contacts the calendar links you add. Those links are stored as plain text in `config.json`, so treat that file as private.

Clipboard history is off until you add the item. It keeps text in memory only, never on disk, and skips what password managers mark as private.

The Slack and Teams items look only at which app sent each Windows notification, never at the text. Mic mute checks which apps are recording and never listens itself.

Quick notes are saved as plain text in `notes.json` in the DeskBar folder, and stay on your PC. Do not keep passwords there.

The Claude usage item asks the Claude Code installed on your PC for your limits (its `/usage` command, which uses no tokens). DeskBar does not read your sign-in. The cost estimate is worked out on your PC from the session files Claude Code keeps, and nothing from them is sent anywhere.
