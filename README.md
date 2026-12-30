# DeskBar

A modern, modular toolbar for Windows 11 that can sit on every display. Built with C# and XAML (WPF) on .NET 10.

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
| Weather | Current weather and a five-day forecast. Click it to set your city. |
| Performance monitor | CPU, memory and network speed, with charts |
| Caps Lock | Lights up while Caps Lock is on. Click to switch it. Num Lock is optional. |

Add more in **Settings > Items**: app launcher, open windows, now playing, volume, disk space, battery, search, show desktop, screenshot, power and separators.

To arrange the bar, drag items in **Settings > Items**, or right-click an item on the bar.

## Get started

You need Windows 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
./build.ps1          # creates dist\DeskBar.exe
./dist/DeskBar.exe
```

Use `./build.ps1 -SelfContained` for a copy that runs on PCs without .NET.

> **Smart App Control:** DeskBar is not code-signed. If Smart App Control is on, Windows blocks it with "An Application Control policy has blocked this file". Signing the app with a trusted certificate solves this.

## Make your own item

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

Settings and the log are in `%APPDATA%\DeskBar`.

## Privacy

DeskBar has no telemetry. The weather item sends the city you enter to [Open-Meteo](https://open-meteo.com), and nothing until you enter one.

## Credits

The look was inspired by [WinRust](https://github.com/HuhDept/WinRust). DeskBar shares no code with it.
