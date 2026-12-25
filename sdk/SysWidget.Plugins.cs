// SysWidget's plugin API: what a DLL plugin compiles against.
// This file is a copy of the API part of SysWidget's Plugins.cs (github.com/SysWidget/SysWidget).
// build.bat turns it into bin\SysWidget.dll, a stand-in for SysWidget.exe: reference it (or the installed
// SysWidget.exe) from your plugin, and don't ship it - at run time your plugin uses SysWidget's own copy.
using System;

namespace SysWidget.Plugins
{
    /// <summary>What a DLL plugin implements (a public class with a parameterless constructor).</summary>
    public interface IPlugin
    {
        /// <summary>Called on SysWidget's UI thread when the plugin is turned on. Add stats, menu items, shortcuts and options here.</summary>
        void Start(IPluginHost host);
        /// <summary>Called when the plugin is turned off, updated or removed, and when SysWidget exits. Stop your timers and threads.</summary>
        void Stop();
    }

    /// <summary>What SysWidget offers a plugin. Every method can be called from any thread.</summary>
    public interface IPluginHost
    {
        /// <summary>The plugin's id from plugin.json.</summary>
        string PluginId { get; }
        /// <summary>SysWidget's version, e.g. "1.7.0".</summary>
        string AppVersion { get; }
        /// <summary>The language SysWidget shows, e.g. "en", "uk", "pt-BR".</summary>
        string Language { get; }
        /// <summary>A folder for the plugin's own files. It's kept when the plugin is updated, and removed with it.</summary>
        string DataFolder { get; }

        /// <summary>Adds or updates a stat. Key: 1-32 of a-z, 0-9, - and _. It shows like CPU or RAM: in the panel,
        /// the mini row and column and their cards; the user can hide it, move it and change its colour.</summary>
        void SetStat(string key, Stat stat);
        void RemoveStat(string key);

        /// <summary>Adds (or renames) an item in the widget's right-click menu.</summary>
        void AddMenuItem(string key, string text, Action click);
        void RemoveMenuItem(string key);

        /// <summary>A keyboard shortcut that works in every app, e.g. "Ctrl+Alt+T". The user can change it or turn it off.</summary>
        void AddHotkey(string key, string title, string shortcut, Action pressed);

        /// <summary>Options in Settings > Plugins. Their values are kept for you; read them with GetSetting.</summary>
        void AddToggle(string key, string title, bool value);
        void AddChoice(string key, string title, string[] options, string value);
        void AddText(string key, string title, string value);
        /// <summary>A toggle reads "1" or "0", a choice reads the chosen option, text reads the text.</summary>
        string GetSetting(string key);
        /// <summary>The user changed an option: (key, new value). Raised on the UI thread.</summary>
        event Action<string, string> SettingChanged;

        /// <summary>A notification from SysWidget's tray icon.</summary>
        void Notify(string title, string text);
        /// <summary>Writes a line to log.txt in DataFolder (and Settings shows the last error).</summary>
        void Log(string text);
        /// <summary>Runs an action on SysWidget's UI thread (needed to show your own windows).</summary>
        void RunOnUi(Action action);
    }

    /// <summary>One stat, drawn like the built-in ones: "LABEL  value  value2", an optional line of text,
    /// and an optional progress bar or graph.</summary>
    public sealed class Stat
    {
        /// <summary>Short label, e.g. "UP" (the plugin's name if empty).</summary>
        public string Label;
        public string Value;
        /// <summary>An optional second value, shown dimmer to the right of the first.</summary>
        public string Value2;
        /// <summary>An optional line under the label (in the panel and the card).</summary>
        public string Text;
        /// <summary>"#RRGGBB"; the user can still pick another colour.</summary>
        public string Color;
        /// <summary>A number to draw as a graph over time (NaN = no graph).</summary>
        public double Graph = double.NaN;
        /// <summary>The graph's top (0 = the highest value shown).</summary>
        public double GraphMax;
        /// <summary>0..1 for a progress bar (NaN = no bar).</summary>
        public double Bar = double.NaN;
        /// <summary>An optional built-in icon for the mini row and column: "mouse", "keyboard" or "headset"
        /// (otherwise the plugin's icon.png, or a puzzle piece). Needs a SysWidget newer than 1.7.1; older versions ignore it.</summary>
        public string Icon;

        public Stat() { }
        public Stat(string label, string value) { Label = label; Value = value; }
        internal Stat Copy() { return (Stat)MemberwiseClone(); }
    }
}
