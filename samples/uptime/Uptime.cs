// Uptime - a SysWidget plugin written as a DLL: how long Windows has been running.
// Shows a stat, an option, a menu item and a keyboard shortcut. Build: build.bat
using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SysWidget.Plugins;

public sealed class UptimePlugin : IPlugin
{
    [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

    IPluginHost host;
    Timer timer;
    string shown;
    bool uk;

    public void Start(IPluginHost h)
    {
        host = h;
        uk = host.Language == "uk";
        host.AddToggle("seconds", uk ? "Показувати секунди" : "Show seconds", false);
        host.AddMenuItem("copy", uk ? "Скопіювати час роботи" : "Copy uptime", Copy);
        host.AddHotkey("started", uk ? "Коли запустилася Windows" : "When Windows started", "Ctrl+Alt+U", ShowStart);
        host.SettingChanged += (key, value) => Update();
        // Start runs on SysWidget's UI thread, so a WinForms timer ticks there too.
        timer = new Timer { Interval = 1000 };
        timer.Tick += delegate { Update(); };
        timer.Start();
        Update();
    }

    public void Stop()
    {
        if (timer != null) { timer.Stop(); timer.Dispose(); timer = null; }
    }

    static TimeSpan Up { get { return TimeSpan.FromMilliseconds(GetTickCount64()); } }

    string Text(TimeSpan t, bool seconds)
    {
        string d = uk ? "д" : "d", hh = uk ? "год" : "h", m = uk ? "хв" : "m", sec = uk ? "с" : "s";
        string r = t.Days > 0 ? t.Days + d + " " + t.Hours + hh + " " + t.Minutes + m : t.Hours > 0 ? t.Hours + hh + " " + t.Minutes + m : t.Minutes + m;
        if (seconds) r += " " + t.Seconds + sec;
        return r;
    }

    void Update()
    {
        string value = Text(Up, host.GetSetting("seconds") == "1");
        if (value == shown) return; // only tell SysWidget when something changed
        shown = value;
        DateTime since = DateTime.Now - Up;
        host.SetStat("uptime", new Stat(uk ? "ПРАЦЮЄ" : "UP", value)
        {
            Text = (uk ? "З " : "Since ") + since.ToString("g", CultureInfo.CurrentCulture),
            Color = "#4DD0E1"
        });
    }

    void Copy()
    {
        Clipboard.SetText(Text(Up, true));
        host.Notify(uk ? "Скопійовано" : "Copied", Text(Up, true));
    }

    void ShowStart()
    {
        DateTime since = DateTime.Now - Up;
        host.Notify(uk ? "Windows запустилася" : "Windows started", since.ToString("f", CultureInfo.CurrentCulture));
    }
}
