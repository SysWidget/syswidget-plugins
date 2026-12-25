# Making a SysWidget plugin

A plugin can:

- **show stats**: each one is drawn like SysWidget's own (a label, a value, an optional second value, a line
  of text, a progress bar or a graph) in the full panel, the mini row, the column and their cards. Users can
  hide it, move it and change its colour like any other stat;
- **add items to the right-click menu** (they appear under *Hide*);
- **add keyboard shortcuts** that work in every app (users can change or turn them off);
- **have options** (toggles, choices, text) in Settings → Plugins. SysWidget keeps their values for you;
- **show notifications** from SysWidget's tray icon, and write a log.

It needs SysWidget 1.7.0 or newer.

## The package

A plugin is a zip. Its top (or its only folder) holds `plugin.json`, the main file and anything else it needs.
An `icon.png` (square, 32×32 or larger), if present, is shown for its stats in the mini row and column.

```json
{
  "id": "uptime",
  "name": "Uptime",
  "version": "1.0.0",
  "description": "How long Windows has been running since it last started.",
  "author": "Your name",
  "type": "dll",
  "main": "Uptime.dll",
  "minApp": "1.7.0",
  "api": 1,
  "homepage": "https://github.com/you/your-plugin",
  "license": "MIT"
}
```

| Field | |
|---|---|
| `id` | 2-40 characters: `a-z`, `0-9` and `-`. Never changes; it's the plugin's folder name |
| `name` | Shown in Settings (40 characters at most) |
| `version` | `1.0.0`; a higher one in the catalog offers an update |
| `description`, `author` | Shown in Settings |
| `type` | `dll` or `exe` |
| `main` | The DLL or program in the zip |
| `class` | Optional, DLL only: the class to create (otherwise the first public class that implements `IPlugin`) |
| `minApp` | Optional: the oldest SysWidget it works with |
| `api` | Optional: the plugin API version, `1` |
| `homepage`, `license` | Optional |

Installed plugins live in `%LOCALAPPDATA%\SysWidget\plugins\<id>\` (next to `SysWidget.exe` in a portable
copy). Each also gets a data folder, `plugins\data\<id>\`, that survives updates: your options
(`settings.ini`), `log.txt` and whatever the plugin keeps there.

## Kind 1: a .NET DLL

Write a public class that implements `SysWidget.Plugins.IPlugin` (.NET Framework 4.x, x64 or AnyCPU):

```csharp
using SysWidget.Plugins;

public sealed class MyPlugin : IPlugin
{
    IPluginHost host;

    public void Start(IPluginHost host)
    {
        this.host = host;
        host.SetStat("hello", new Stat("HI", "42") { Text = "A line of text", Color = "#4FC3F7" });
        host.AddMenuItem("say", "Say hello", () => host.Notify("Hello", "from my plugin"));
        host.AddHotkey("say", "Say hello", "Ctrl+Alt+H", () => host.Notify("Hello", "from a shortcut"));
        host.AddToggle("loud", "Be loud", false);
        host.SettingChanged += (key, value) => { /* "loud" is now "1" or "0" */ };
    }

    public void Stop() { /* stop timers and threads */ }
}
```

Compile it against SysWidget's API: either reference the installed `C:\Program Files\SysWidget\SysWidget.exe`,
or build `sdk\bin\SysWidget.dll` with `sdk\build.bat` and reference that. **Don't ship either one** in your
zip: at run time the plugin uses SysWidget's own copy. See [samples/uptime](../samples/uptime).

- `Start` and `Stop` run on SysWidget's UI thread; so do menu items, shortcuts, `SettingChanged` and
  `RunOnUi`. Every host method can be called from any thread.
- Don't block the UI thread: do slow work on your own thread or a timer and call `SetStat` from there.
- An exception from your code is caught: Settings shows it, and the plugin keeps running (an exception in
  `Start` stops it). A crash in your own threads, or code that hangs, takes SysWidget down with it, so be careful,
  or prefer a program (below).
- SysWidget loads a copy of the plugin's folder, so updating or removing it works while it runs.

### The API

```csharp
public interface IPluginHost
{
    string PluginId { get; }      // from plugin.json
    string AppVersion { get; }    // "1.7.0"
    string Language { get; }      // the language SysWidget shows: "en", "uk", "pt-BR"...
    string DataFolder { get; }    // your folder (kept on update, removed with the plugin)

    void SetStat(string key, Stat stat);   // add or update; keys: 1-32 of a-z 0-9 - _
    void RemoveStat(string key);
    void AddMenuItem(string key, string text, Action click);   // the same key again renames it
    void RemoveMenuItem(string key);
    void AddHotkey(string key, string title, string shortcut, Action pressed);   // "Ctrl+Alt+T"
    void AddToggle(string key, string title, bool value);
    void AddChoice(string key, string title, string[] options, string value);
    void AddText(string key, string title, string value);
    string GetSetting(string key);          // "1"/"0", the chosen option, or the text
    event Action<string, string> SettingChanged;   // (key, value)
    void Notify(string title, string text);
    void Log(string text);                  // DataFolder\log.txt
    void RunOnUi(Action action);
}

public sealed class Stat
{
    public string Label;      // short, e.g. "UP" (the plugin's name if empty)
    public string Value;      // e.g. "3d 4h"
    public string Value2;     // optional, dimmer, to the right
    public string Text;       // optional line under it (panel and card)
    public string Color;      // "#RRGGBB" (the user can pick another)
    public double Graph;      // a number to draw over time (NaN = none); sampled with the widget
    public double GraphMax;   // the graph's top (0 = the highest value shown)
    public double Bar;        // 0..1 progress bar (NaN = none)
    public string Icon;       // optional built-in icon in the mini row and column: "mouse", "keyboard", "headset" (SysWidget newer than 1.7.1; older ones ignore it)
}
```

Shortcuts are written like `Ctrl+Alt+T`, `Ctrl+Shift+F5`, `Win+Alt+1`: modifiers `Ctrl`, `Alt`, `Shift`,
`Win`, then a letter, digit, `F1`-`F24`, `Space`, `Enter`, `Tab`, `Esc`, `Insert`, `Delete`, `Home`, `End`,
`PageUp`, `PageDown`, `Left`, `Up`, `Right`, `Down`, `PrintScreen` or `Pause`. A shortcut needs a modifier
(F-keys don't). If another app already uses it, Settings says so.

## Kind 2: a program (any language)

SysWidget starts `main` with the argument `--syswidget`, in the plugin's folder, without a window, and talks
to it over its standard input and output: **one JSON object per line, UTF-8**. The environment has
`SYSWIDGET_DATA` (the data folder) and `SYSWIDGET_LANG` (the language).

The program writes to its **standard output**:

```json
{"op":"stat","key":"temp","label":"TEMP","value":"21°C","value2":"60%","text":"Kyiv","color":"#4FC3F7","graph":21.5,"graphMax":40,"bar":0.6}
{"op":"removeStat","key":"temp"}
{"op":"menu","key":"refresh","text":"Refresh the weather"}
{"op":"removeMenu","key":"refresh"}
{"op":"hotkey","key":"refresh","title":"Refresh the weather","shortcut":"Ctrl+Alt+R"}
{"op":"toggle","key":"metric","title":"Metric units","value":true}
{"op":"choice","key":"city","title":"City","options":["Kyiv","Lviv"],"value":"Kyiv"}
{"op":"text","key":"apikey","title":"API key","value":""}
{"op":"notify","title":"Weather","text":"It's raining"}
{"op":"log","text":"something for the log"}
```

and reads from its **standard input**:

```json
{"op":"hello","api":1,"app":"1.7.0","lang":"en","data":"C:\\Users\\you\\AppData\\Local\\SysWidget\\plugins\\data\\weather"}
{"op":"setting","key":"city","value":"Lviv"}
{"op":"menu","key":"refresh"}
{"op":"hotkey","key":"refresh"}
{"op":"stop"}
```

- `hello` comes first. Right after you declare an option, SysWidget sends its current value as a `setting`
  message, and again whenever the user changes it.
- After `stop`, standard input closes. Exit within 2 seconds (SysWidget ends the program after that). Also exit
  when standard input closes: SysWidget is gone. (It ends with SysWidget anyway: it runs in a job object.)
- A `stat` can also carry `"icon":"mouse"` (or `"keyboard"`, `"headset"`) for a built-in icon in the mini row and column
  (SysWidget newer than 1.7.1; older ones ignore it).
- Only send a `stat` when something changed; a few times a second at most.
- Anything on standard error goes to the plugin's `log.txt`. If the program exits on its own, Settings shows
  that it stopped.
- `type` is `exe`, so the program has to be one: compile it, or package a script (PyInstaller, pkg, …).

A minimal one in Python (packaged with `pyinstaller --onefile --noconsole`):

```python
import json, sys, threading, time

def send(**m):
    sys.stdout.write(json.dumps(m) + "\n"); sys.stdout.flush()

def tick():
    while True:
        send(op="stat", key="clock", label="TIME", value=time.strftime("%H:%M:%S"))
        time.sleep(1)

send(op="menu", key="hi", text="Say hi")
threading.Thread(target=tick, daemon=True).start()
for line in sys.stdin:                 # ends when SysWidget closes it
    m = json.loads(line)
    if m.get("op") == "stop": break
    if m.get("op") == "menu" and m.get("key") == "hi":
        send(op="notify", title="Hi", text="from Python")
```

See [samples/world-clock](../samples/world-clock) for a complete one in C#.

## Testing

1. Zip your plugin (plugin.json at the top).
2. SysWidget → Settings → Plugins → **Install from file…**. Installing the same id again replaces it.
3. Problems show under the plugin's name; details are in `plugins\data\<id>\log.txt` (**Open folder**).

## Publishing it here

1. Put the zip somewhere it stays, at an https address: a GitHub release of your plugin's repository is best.
2. Fork this repository and add `plugins/<id>.json`: your plugin.json plus where to download it:

   ```json
   {
     "id": "my-plugin",
     "name": "My plugin",
     "version": "1.0.0",
     "description": "What it does, in a sentence.",
     "author": "Your name",
     "type": "exe",
     "main": "MyPlugin.exe",
     "minApp": "1.7.0",
     "homepage": "https://github.com/you/my-plugin",
     "license": "MIT",
     "download": {
       "url": "https://github.com/you/my-plugin/releases/download/v1.0.0/my-plugin-1.0.0.zip",
       "sha256": "the zip's SHA-256 (PowerShell: Get-FileHash my-plugin-1.0.0.zip)"
     }
   }
   ```

3. Open a pull request. A check downloads the zip and makes sure the SHA-256 and the zip's own plugin.json match.
   After a review and the merge, index.json is rebuilt and SysWidget lists your plugin.
4. To update it, publish a new zip and change `version` and `download` in a new pull request.

What gets a plugin in:

- its source is public (the homepage), so the review can read what it does;
- it does what its description says and nothing more: no ads, no tracking, no collecting data that
  isn't needed for what it does, nothing downloaded and run later;
- a release zip that never changes (a new version gets a new zip and a new SHA-256).
