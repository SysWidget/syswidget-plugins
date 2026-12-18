// World clock - a SysWidget plugin written as a program: the time in another city.
// SysWidget starts it with --syswidget and the two talk in JSON, one object per line, over the
// program's standard input and output (see docs/making-plugins.md). Any language works the same way.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

static class WorldClock
{
    // City, Windows time zone, short label
    static readonly string[][] Cities =
    {
        new[] { "New York", "Eastern Standard Time", "NYC" },
        new[] { "Los Angeles", "Pacific Standard Time", "LA" },
        new[] { "London", "GMT Standard Time", "LDN" },
        new[] { "Berlin", "W. Europe Standard Time", "BER" },
        new[] { "Kyiv", "FLE Standard Time", "KYIV" },
        new[] { "Dubai", "Arabian Standard Time", "DXB" },
        new[] { "Delhi", "India Standard Time", "DEL" },
        new[] { "Beijing", "China Standard Time", "BJS" },
        new[] { "Tokyo", "Tokyo Standard Time", "TYO" },
        new[] { "Sydney", "AUS Eastern Standard Time", "SYD" },
        new[] { "UTC", "UTC", "UTC" },
    };

    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    static readonly object gate = new object();
    static TextWriter output;
    static string city = "Tokyo"; static bool h24 = true; static string last;

    [STAThread] // the clipboard needs it
    static int Main(string[] args)
    {
        if (Array.IndexOf(args, "--syswidget") < 0)
        {
            MessageBox.Show("This is a plugin for SysWidget. Install it in SysWidget: Settings > Plugins.", "World clock");
            return 1;
        }
        output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
        var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));

        var names = new List<string>(); foreach (var c in Cities) names.Add(c[0]);
        Send("op", "choice", "key", "city", "title", "City", "options", names, "value", city);
        Send("op", "toggle", "key", "h24", "title", "24-hour clock", "value", h24);
        Send("op", "menu", "key", "copy", "text", "Copy the time in " + city);

        new Thread(Ticker) { IsBackground = true }.Start();

        string line;
        while ((line = input.ReadLine()) != null) // ends when SysWidget closes our input
        {
            Dictionary<string, object> m;
            try { m = Json.DeserializeObject(line) as Dictionary<string, object>; } catch { continue; }
            if (m == null) continue;
            string op = Str(m, "op");
            if (op == "stop") break;
            if (op == "setting")
            {
                string key = Str(m, "key"), value = Str(m, "value");
                lock (gate)
                {
                    if (key == "city" && Find(value) != null) city = value;
                    if (key == "h24") h24 = value == "1";
                    last = null; // draw again
                }
                Send("op", "menu", "key", "copy", "text", "Copy the time in " + city);
                Update();
            }
            else if (op == "menu" && Str(m, "key") == "copy")
            {
                string t = Now().ToString(h24 ? "HH:mm" : "h:mm tt", CultureInfo.InvariantCulture);
                Clipboard.SetText(t);
                Send("op", "notify", "title", city, "text", t + " (copied)");
            }
        }
        return 0;
    }

    static void Ticker() { while (true) { Update(); Thread.Sleep(1000); } }

    static void Update()
    {
        string label, value, value2, text;
        lock (gate)
        {
            var c = Find(city);
            DateTime t = Now();
            label = c[2];
            value = t.ToString(h24 ? "HH:mm" : "h:mm tt", CultureInfo.InvariantCulture);
            double diff = Math.Round((t - DateTime.Now).TotalHours * 2) / 2;
            value2 = diff == 0 ? "" : (diff > 0 ? "+" : "") + diff.ToString("0.#", CultureInfo.InvariantCulture) + "h";
            text = city + ", " + t.ToString("dddd d MMMM", CultureInfo.InvariantCulture);
            if (value + value2 + text == last) return; // nothing new to say
            last = value + value2 + text;
        }
        Send("op", "stat", "key", "time", "label", label, "value", value, "value2", value2 == "" ? null : value2, "text", text, "color", "#FFD54F");
    }

    static string[] Find(string name) { foreach (var c in Cities) if (c[0] == name) return c; return null; }

    static DateTime Now()
    {
        var c = Find(city);
        try { return TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, c[1]); }
        catch { return DateTime.UtcNow; }
    }

    static void Send(params object[] kv)
    {
        var m = new Dictionary<string, object>();
        for (int i = 0; i + 1 < kv.Length; i += 2) if (kv[i + 1] != null) m[(string)kv[i]] = kv[i + 1];
        lock (gate) output.WriteLine(Json.Serialize(m));
    }

    static string Str(Dictionary<string, object> m, string k) { object v; return m.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null; }
}
