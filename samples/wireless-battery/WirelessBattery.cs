// Wireless Battery - a SysWidget plugin (program kind): battery of wireless mice, keyboards and headsets,
// read straight from their USB dongles over HID. No vendor software needed (no G HUB, no Ajazz driver).
//   Logitech: HID++ 2.0 through LIGHTSPEED/Unifying/Bolt receivers, G-series headset dongles and cables.
//   Ajazz AK820 Pro family: 0C45:FDFD 2.4G dongle, vendor report on usage page FF60 (battery query only).
// Only read-only queries are sent. Nothing is stored or sent anywhere. Build: build.bat
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

static class App
{
    static readonly object outLock = new object();
    static bool uk;
    static volatile bool stop;
    static bool notifyLow = true;
    static int intervalSec = 60;
    static readonly AutoResetEvent wake = new AutoResetEvent(false);
    static readonly Dictionary<string, Shown> shown = new Dictionary<string, Shown>();

    class Shown { public string Json, Path; public int Misses; public bool Warned; public Reading Last; }

    static string T(string en, string ukr) { return uk ? ukr : en; }

    static StreamWriter outw;
    static void Send(string json) { lock (outLock) { outw.Write(json + "\n"); outw.Flush(); } }
    static string Q(string s)
    {
        var b = new StringBuilder("\"");
        foreach (char c in s ?? "")
        {
            if (c == '"') b.Append("\\\""); else if (c == '\\') b.Append("\\\\");
            else if (c < 32) b.Append("\\u" + ((int)c).ToString("x4")); else b.Append(c);
        }
        return b.Append('"').ToString();
    }
    internal static Action<string> LogSink = null;   // set by the diagnostic script, which has no stdout protocol
    internal static void Log(string s) { if (LogSink != null) { LogSink(s); return; } Send("{\"op\":\"log\",\"text\":" + Q(s) + "}"); }

    static void Main()
    {
        var utf8 = new UTF8Encoding(false);
        outw = new StreamWriter(Console.OpenStandardOutput(), utf8);
        var input = new StreamReader(Console.OpenStandardInput(), utf8);
        uk = (Environment.GetEnvironmentVariable("SYSWIDGET_LANG") ?? "").StartsWith("uk");

        Send("{\"op\":\"toggle\",\"key\":\"notify\",\"title\":" + Q(T("Warn when a battery is low (15%)", "Попереджати про низький заряд (15%)")) + ",\"value\":true}");
        Send("{\"op\":\"choice\",\"key\":\"interval\",\"title\":" + Q(T("Check every", "Перевіряти кожні")) + ",\"options\":[\"30 s\",\"1 min\",\"5 min\"],\"value\":\"1 min\"}");

        var worker = new Thread(Work) { IsBackground = true };
        worker.Start();

        string line;
        while ((line = input.ReadLine()) != null)
        {
            string op = Field(line, "op");
            if (op == "stop") break;
            if (op == "setting")
            {
                string k = Field(line, "key"), v = Field(line, "value");
                if (k == "notify") notifyLow = v == "1" || v == "true";
                else if (k == "interval") { intervalSec = v == "30 s" ? 30 : v == "5 min" ? 300 : 60; wake.Set(); }
            }
            else if (op == "menu" && Field(line, "key") == "refresh") wake.Set();
        }
        stop = true; wake.Set();
        worker.Join(1500);
        Hid.CloseAll();
    }

    static string Field(string json, string name)
    {
        var m = Regex.Match(json, "\"" + name + "\"\\s*:\\s*(?:\"((?:[^\"\\\\]|\\\\.)*)\"|(true|false|-?[0-9.]+))");
        if (!m.Success) return "";
        if (m.Groups[1].Success) return Regex.Unescape(m.Groups[1].Value);
        string v = m.Groups[2].Value; return v == "true" ? "1" : v == "false" ? "0" : v;
    }

    static void Work()
    {
        Send("{\"op\":\"menu\",\"key\":\"refresh\",\"text\":" + Q(T("Refresh batteries", "Оновити заряд батарей")) + "}");
        while (!stop)
        {
            var seen = new HashSet<string>();
            try
            {
                foreach (Reading r in Drivers.ReadAll())
                {
                    seen.Add(r.Key);
                    Publish(r, false);
                }
            }
            catch (Exception e) { Log("scan failed: " + e.Message); }
            // A device that doesn't answer (a sleeping mouse, a keyboard out of range) keeps its last value, marked
            // "no signal" after two missed rounds. The stat goes away only when its dongle is unplugged.
            foreach (string key in new List<string>(shown.Keys))
            {
                if (seen.Contains(key)) continue;
                var s = shown[key];
                s.Misses++;
                bool bt = s.Path != null && s.Path.StartsWith("bt:");
                if (!Drivers.Present.Contains(s.Path) && (!bt || s.Misses >= 2)) { Send("{\"op\":\"removeStat\",\"key\":" + Q(key) + "}"); shown.Remove(key); }
                else if (s.Misses == 2 && s.Last != null) Publish(s.Last, true);
            }
            wake.WaitOne(intervalSec * 1000);
        }
    }

    static void Publish(Reading r, bool stale)
    {
        Shown s;
        if (!stale && !r.Off && r.Percent < 0) return;       // level unknown: show nothing (or keep what was shown)
        if (!shown.TryGetValue(r.Key, out s)) shown[r.Key] = s = new Shown();
        if (!stale) { s.Misses = 0; s.Last = r; }
        s.Path = r.Path;
        string label = r.Kind == Kind.Mouse ? T("MOUSE", "МИША") : r.Kind == Kind.Keyboard ? T("KEYS", "КЛАВ") : r.Kind == Kind.Headset ? T("HEADSET", "НАВУШ") : T("BATT", "БАТ");
        string value, color; double bar = double.NaN;
        string text = r.Name + (stale ? " · " + T("no signal", "немає сигналу") : "");
        if (r.Off) { value = T("off", "вимк."); color = "#78909C"; }
        else if (r.Percent < 0) { value = "?"; color = "#78909C"; }
        else
        {
            value = r.Percent + "%";
            bar = r.Percent / 100.0;
            color = r.Charging ? "#4FC3F7" : r.Percent <= 15 ? "#EF5350" : r.Percent <= 30 ? "#FFCA28" : "#66BB6A";
            if (r.Charging) text += " · " + T("charging", "заряджається");
        }
        string json = "{\"op\":\"stat\",\"key\":" + Q(r.Key) + ",\"label\":" + Q(label) + ",\"value\":" + Q(value) +
            ",\"text\":" + Q(text) + ",\"color\":\"" + color + "\"" +
            (r.Kind == Kind.Other ? "" : ",\"icon\":\"" + r.Kind.ToString().ToLowerInvariant() + "\"") +
            (double.IsNaN(bar) ? "" : ",\"bar\":" + bar.ToString("0.###", CultureInfo.InvariantCulture)) + "}";
        if (json != s.Json) { s.Json = json; Send(json); }

        bool low = !r.Off && r.Percent >= 0 && r.Percent <= 15 && !r.Charging;
        if (low && !s.Warned && notifyLow)
        {
            s.Warned = true;
            Send("{\"op\":\"notify\",\"title\":" + Q(T("Battery low", "Низький заряд")) + ",\"text\":" + Q(r.Name + ": " + r.Percent + "%") + "}");
        }
        else if (!low && (r.Charging || r.Percent > 20)) s.Warned = false;
    }
}

enum Kind { Other, Mouse, Keyboard, Headset }

class Reading
{
    public string Key, Name, Path; public Kind Kind; public int Percent = -1; public bool Charging, Off;
}

// ---------------- drivers ----------------
static class Drivers
{
    static readonly Dictionary<string, LogiDev> logi = new Dictionary<string, LogiDev>();   // receiver path + slot
    static DateTime lastSlotScan = DateTime.MinValue;
    public static HashSet<string> Present = new HashSet<string>();

    public static IEnumerable<Reading> ReadAll()
    {
        var list = new List<Reading>();
        List<HidInfo> all = Hid.Enumerate(0x046D, 0x0C45, 0x1532, 0x1038, 0x1B1C, 0x3151);
        bool scanSlots = (DateTime.UtcNow - lastSlotScan).TotalMinutes >= 5;
        if (scanSlots) lastSlotScan = DateTime.UtcNow;

        Present = new HashSet<string>();
        foreach (HidInfo h in all) Present.Add(h.Path);
        foreach (HidInfo h in all)
        {
            int before = list.Count;
            try
            {
                if (h.Vid == 0x046D && h.Out >= 20 && (h.Page == 0xFF00 || h.Page == 0xFF43)) ReadLogitech(h, scanSlots, list);
                else if (h.Vid == 0x0C45 && h.Page == 0xFF60 && h.Usage == 0x61 && h.Out == 33) ReadAjazz(h, list);
                else if (h.Vid == 0x1532 && h.Feat == 91) ReadRazer(h, list);
                else if (h.Vid == 0x1038 && h.Page == 0xFFC0 && h.Usage == 1) ReadSteel(h, list);
                else if (h.Vid == 0x1B1C && h.Page == 0xFFC5 && h.Usage == 1) ReadCorsair(h, list);
                else if (h.Vid == 0x3151 && h.Pid == 0x5007 && h.Page == 0xFFFF && h.Usage == 2) ReadRongyuan(h, list);
            }
            catch (Exception e) { App.Log("read " + h.Vid.ToString("x4") + ":" + h.Pid.ToString("x4") + ": " + e.Message); Hid.Drop(h.Path); }
            for (int i = before; i < list.Count; i++) list[i].Path = h.Path;
        }
        try { Bluetooth.Read(list); } catch (Exception e) { App.Log("bluetooth: " + e.Message); }
        // the mouse also answers on its dock while on Bluetooth: show the Bluetooth entry only
        bool btAj = false;
        foreach (var x in list) if (x.Key.StartsWith("bt-") && x.Kind == Kind.Mouse && x.Name.ToLower().StartsWith("aj")) btAj = true;
        if (btAj) list.RemoveAll(x => x.Key.StartsWith("ajazz-") && x.Kind == Kind.Mouse);
        return list;
    }

    // ----- Logitech HID++ 2.0 -----
    class LogiDev { public byte Idx; public bool Probed; public byte Batt, BattFeat; public string Name; public Kind Kind; public int Fails; public bool Logged; }

    static void ReadLogitech(HidInfo h, bool scanSlots, List<Reading> list)
    {
        Chan ch = Hid.Open(h);
        bool receiver = h.Page == 0xFF00;                 // receivers: devices on slots 1..6; others: the device itself (0xFF)
        var idxs = new List<byte>();
        if (receiver)
        {
            bool any = false;
            for (byte i = 1; i <= 6; i++) { LogiDev x; if (logi.TryGetValue(h.Path + "#" + i, out x) && x.Batt != 0) any = true; }
            for (byte i = 1; i <= 6; i++) { if (logi.ContainsKey(h.Path + "#" + i) || scanSlots || !any) idxs.Add(i); }
        }
        else idxs.Add(0xFF);

        foreach (byte idx in idxs)
        {
            string k = h.Path + "#" + idx;
            LogiDev d;
            if (!logi.TryGetValue(k, out d)) logi[k] = d = new LogiDev { Idx = idx };
            if (!d.Probed)
            {
                d.Probed = true;
                int timeout = receiver ? 500 : 500;
                foreach (ushort f in new ushort[] { 0x1004, 0x1000, 0x1001, 0x1F20 })
                {
                    byte[] r = ch.Hidpp(idx, 0, 0, timeout, (byte)(f >> 8), (byte)f);
                    if (r != null && r[2] != 0xFF && r[4] != 0) { SetFeat(d, f, r[4]); break; }
                    if (r == null || (r[2] == 0xFF && r[5] == 0x02)) break;   // no answer / device off: no point asking for the other features
                }
                if (d.Batt != 0)
                {
                    LogiName(ch, d, h);
                }
                else if (receiver) { logi.Remove(k); continue; }
            }
            if (d.Batt == 0)
            {   // dongle alone (e.g. headset off): feature table unknown, try once more later
                if (!receiver) { d.Probed = false; if (h.Pid == 0x0AC4) { list.Add(new Reading { Key = Key(h, idx), Name = HeadsetName(h), Kind = Kind.Headset, Off = true }); } }
                continue;
            }
            Reading rd = LogiRead(ch, d, h);
            if (rd != null) list.Add(rd);
        }
    }

    static void SetFeat(LogiDev d, ushort feat, byte index) { d.Batt = index; d.BattFeat = (byte)(feat == 0x1004 ? 4 : feat == 0x1000 ? 0 : feat == 0x1001 ? 1 : 2); d.Fails = 0; if (feat == 0x1000) d.BattFeat = 10; }

    static string HeadsetName(HidInfo h) { return string.IsNullOrEmpty(h.Product) || h.Product.StartsWith("USB") ? "Logitech headset" : h.Product.Replace(" Wireless Gaming Headset", "").Replace(" Gaming Headset", ""); }
    static string Key(HidInfo h, byte idx) { return ("logi-" + h.Pid.ToString("x4") + "-" + idx.ToString("x2")); }

    static void LogiName(Chan ch, LogiDev d, HidInfo h)
    {
        d.Name = HeadsetName(h); d.Kind = h.Page == 0xFF43 ? Kind.Headset : Kind.Other;
        byte[] r = ch.Hidpp(d.Idx, 0, 0, 500, 0x00, 0x05);          // DEVICE_NAME_TYPE
        if (r == null || r[2] == 0xFF || r[4] == 0) return;
        byte f = r[4];
        byte[] c = ch.Hidpp(d.Idx, f, 0, 500);                      // fn0: name length
        byte[] t = ch.Hidpp(d.Idx, f, 2, 500);                      // fn2: device type
        if (t != null && t[2] != 0xFF)
        {
            int ty = t[4];
            d.Kind = ty == 0 ? Kind.Keyboard : ty == 3 || ty == 4 || ty == 5 ? Kind.Mouse : ty == 8 ? Kind.Headset : Kind.Other;
        }
        if (c != null && c[2] != 0xFF && c[4] > 0)
        {
            var sb = new StringBuilder(); int len = c[4];
            for (int off = 0; off < len && sb.Length < 60; )
            {
                byte[] n = ch.Hidpp(d.Idx, f, 1, 500, (byte)off);
                if (n == null || n[2] == 0xFF) break;
                int got = 0;
                for (int i = 4; i < n.Length && off + got < len; i++) { if (n[i] == 0) break; sb.Append((char)n[i]); got++; }
                if (got == 0) break; off += got;
            }
            if (sb.Length >= len) d.Name = sb.ToString().Replace("Wireless ", "").Replace("Gaming ", "").Trim();
        }
    }

    static Reading LogiRead(Chan ch, LogiDev d, HidInfo h)
    {
        int fn = d.BattFeat == 4 ? 1 : 0;
        byte[] r = ch.Hidpp(d.Idx, d.Batt, fn, 600);
        var rd = new Reading { Key = Key(h, d.Idx), Name = d.Name, Kind = d.Kind };
        if (!d.Logged && r != null) { d.Logged = true; App.Log(rd.Key + " feat " + d.BattFeat + " idx " + d.Batt + " reply " + BitConverter.ToString(r, 0, 10)); }
        if (r == null) { if (++d.Fails >= 2 && h.Page == 0xFF00) { d.Probed = false; d.Batt = 0; } return null; }
        if (r[2] == 0xFF)
        {
            if (r[5] == 0x02) { rd.Off = true; return rd; }            // device not reachable (headset off, mouse gone)
            return null;
        }
        d.Fails = 0;
        if (d.BattFeat == 4)            // 0x1004 unified: %, level, status (0 discharging, 1/4 charging, 2/3 full)
        {
            rd.Percent = r[4]; int st = r[6];
            rd.Charging = st == 1 || st == 4;
            if (rd.Percent == 0 && r[5] != 1) rd.Percent = r[5] == 8 ? 100 : r[5] == 4 ? 60 : r[5] == 2 ? 25 : 5;
        }
        else if (d.BattFeat == 10)      // 0x1000 battery status: %, next level, status
        {
            rd.Percent = r[4]; int st = r[6]; rd.Charging = st == 1 || st == 2 || st == 4;
        }
        else                            // 0x1001 voltage / 0x1F20 ADC: mV, flags
        {
            int mv = (r[4] << 8) | r[5]; int fl = r[6];
            if (d.BattFeat == 2) { if ((fl & 1) == 0) return null; rd.Charging = (fl & 2) != 0; }
            else rd.Charging = (fl & 0x80) != 0;
            rd.Percent = VoltPercent(mv);
        }
        return rd;
    }

    static readonly int[] mvs = { 3500, 3579, 3646, 3671, 3717, 3751, 3778, 3811, 3859, 3922, 3989, 4067, 4186 };
    static readonly int[] pcs = { 0, 2, 5, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100 };
    static int VoltPercent(int mv)
    {
        if (mv >= 4186) return 100; if (mv <= 3500) return 0;
        for (int i = 1; i < mvs.Length; i++)
            if (mv <= mvs[i]) return (int)Math.Round(pcs[i - 1] + (pcs[i] - pcs[i - 1]) * (mv - mvs[i - 1]) / (double)(mvs[i] - mvs[i - 1]));
        return 100;
    }


    // ----- Razer wireless mice (documented in OpenRazer): 90-byte feature report, class 0x07: 0x80 = battery (0-255), 0x84 = charging -----
    // Known product ids only; the transaction id differs per model. NOT tested on real hardware yet.
    static readonly Dictionary<ushort, KeyValuePair<string, byte>> razer = BuildRazer();
    static Dictionary<ushort, KeyValuePair<string, byte>> BuildRazer()
    {
        var d = new Dictionary<ushort, KeyValuePair<string, byte>>();
        Action<byte, string, ushort[]> add = (txn, name, pids) => { foreach (ushort p in pids) d[p] = new KeyValuePair<string, byte>(name, txn); };
        add(0x3F, "DeathAdder V2 Pro", new ushort[] { 0x007C, 0x007D });
        add(0x3F, "Lancehead Wireless", new ushort[] { 0x005A, 0x0070 });
        add(0x3F, "Mamba Wireless", new ushort[] { 0x0072, 0x0073 });
        add(0xFF, "Viper Ultimate", new ushort[] { 0x007A, 0x007B });
        add(0xFF, "Basilisk X HyperSpeed", new ushort[] { 0x0083 });
        add(0x1F, "Basilisk Ultimate", new ushort[] { 0x0086, 0x0088 });
        add(0x1F, "Naga Pro", new ushort[] { 0x008F, 0x0090 });
        add(0x1F, "Viper V2 Pro", new ushort[] { 0x00A5, 0x00A6 });
        add(0x1F, "Naga V2 Pro", new ushort[] { 0x00A7, 0x00A8 });
        add(0x1F, "Basilisk V3 Pro", new ushort[] { 0x00AA, 0x00AB });
        add(0x1F, "Cobra Pro", new ushort[] { 0x00AF, 0x00B0 });
        add(0x1F, "DeathAdder V3 Pro", new ushort[] { 0x00B6, 0x00B7, 0x00C2, 0x00C3 });
        add(0x1F, "DeathAdder V3 HyperSpeed", new ushort[] { 0x00C4, 0x00C5 });
        add(0x1F, "DeathAdder V4 Pro", new ushort[] { 0x00BE, 0x00BF });
        add(0x1F, "Viper V3 Pro", new ushort[] { 0x00C0, 0x00C1 });
        add(0x1F, "Viper V4 Pro", new ushort[] { 0x00E5, 0x00E6 });
        add(0x1F, "Basilisk V3 Pro 35K", new ushort[] { 0x00CC, 0x00CD });
        add(0x1F, "Pro Click", new ushort[] { 0x0077, 0x0080, 0x00D0, 0x00D1 });
        add(0x1F, "Cobra HyperSpeed", new ushort[] { 0x00DA, 0x00DB });
        add(0x1F, "Razer mouse", new ushort[] { 0x006F, 0x00B3, 0x00B4 });   // receivers
        return d;
    }

    static byte[] RazerCall(SafeFileHandle fh, byte txn, byte cmd)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var o = new byte[91];                       // [0] report id 0, then the 90-byte report
            o[2] = txn; o[6] = 0x02; o[7] = 0x07; o[8] = cmd;
            byte crc = 0; for (int i = 2 + 1; i < 88 + 1; i++) crc ^= o[i];
            o[89] = crc;
            if (!Hid.HidD_SetFeature(fh, o, 91)) return null;
            Thread.Sleep(60);
            var r = new byte[91];
            if (!Hid.HidD_GetFeature(fh, r, 91)) return null;
            if (r[1] == 0x02 && r[7] == 0x07 && r[8] == cmd) return r;   // successful
            if (r[1] != 0x01) return null;                               // not "busy": give up
            Thread.Sleep(80);
        }
        return null;
    }

    static void ReadRazer(HidInfo h, List<Reading> list)
    {
        KeyValuePair<string, byte> dev;
        if (!razer.TryGetValue(h.Pid, out dev)) return;
        string key = "razer-" + h.Pid.ToString("x4");
        foreach (Reading x in list) if (x.Key == key) return;       // another collection already answered
        SafeFileHandle fh = Hid.CreateFile(h.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (fh.IsInvalid) fh = Hid.CreateFile(h.Path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (fh.IsInvalid) return;
        using (fh)
        {
            byte[] b = RazerCall(fh, dev.Value, 0x80);
            if (b == null) return;
            if (!razerLogged) { razerLogged = true; App.Log("razer " + key + " reply " + BitConverter.ToString(b, 0, 12)); }
            int pct = (b[10] * 100 + 127) / 255;
            byte[] c = RazerCall(fh, dev.Value, 0x84);
            list.Add(new Reading { Key = key, Name = dev.Key, Kind = Kind.Mouse, Percent = pct, Charging = c != null && c[10] == 1 });
        }
    }
    static bool razerLogged;


    // ----- SteelSeries Arctis Nova 7 family and Arctis 7+ (HeadsetControl + Linux hid-steelseries): usage page FFC0, query {00, B0} -----
    // Untested on real hardware. Anything out of range is ignored.
    static readonly HashSet<ushort> steelNova7Discrete = new HashSet<ushort> { 0x2202, 0x2206, 0x220A, 0x223A, 0x227A, 0x22A4 };   // level 0-4
    static readonly HashSet<ushort> steelNova7Percent = new HashSet<ushort> { 0x227E, 0x2258, 0x229E, 0x22A1, 0x22AD, 0x22A9, 0x22A5 };   // level 0-100
    static readonly HashSet<ushort> steelArctis7Plus = new HashSet<ushort> { 0x220E, 0x2212, 0x2216, 0x2236 };                    // level 0-4, other offset

    static void ReadSteel(HidInfo h, List<Reading> list)
    {
        bool nova = steelNova7Discrete.Contains(h.Pid) || steelNova7Percent.Contains(h.Pid), plus = steelArctis7Plus.Contains(h.Pid);
        if (!nova && !plus) return;
        Chan ch = Hid.Open(h);
        var m = new byte[3]; m[1] = 0xB0;                               // [0] = report id 0
        byte[] r = ch.Transact(m, 700, x => x.Length >= 6);
        if (r == null) return;
        // ReadFile includes the (zero) report id first, so the documented data[n] is r[n + 1]
        string name = string.IsNullOrEmpty(h.Product) ? "SteelSeries headset" : h.Product.Replace("SteelSeries ", "");
        var rd = new Reading { Key = "steel-" + h.Pid.ToString("x4"), Name = name, Kind = Kind.Headset };
        int level;
        if (nova)
        {
            if (r[4] == 0) { rd.Off = true; list.Add(rd); return; }                  // data[3] == 0: headset off
            rd.Charging = r[4] == 1 || r[4] == 2;
            level = r[3];
            if (steelNova7Discrete.Contains(h.Pid)) { if (level > 4) return; level *= 25; }
        }
        else
        {
            if (r[2] == 1) { rd.Off = true; list.Add(rd); return; }                  // data[1] == 1: headset off
            rd.Charging = r[4] == 1;
            level = r[3]; if (level > 4) return; level *= 25;
        }
        if (level < 0 || level > 100) return;
        rd.Percent = level; list.Add(rd);
    }

    // ----- Corsair wireless headsets (HeadsetControl): usage page FFC5, query {C9, 64}, level = byte 2 & 7F, status = byte 4 -----
    static readonly HashSet<ushort> corsairPids = new HashSet<ushort> { 0x1B27, 0x0A14, 0x0A16, 0x0A17, 0x0A1D, 0x0A1A, 0x1B2A, 0x1B23, 0x1B29, 0x0A55, 0x0A51, 0x0A52, 0x0A38, 0x0A4F, 0x0A2B, 0x0A75, 0x0A56 };

    static void ReadCorsair(HidInfo h, List<Reading> list)
    {
        if (!corsairPids.Contains(h.Pid)) return;
        Chan ch = Hid.Open(h);
        var m = new byte[2]; m[0] = 0xC9; m[1] = 0x64;
        byte[] r = ch.Transact(m, 700, x => x.Length >= 5);
        if (r == null) return;
        var rd = new Reading { Key = "corsair-" + h.Pid.ToString("x4"), Name = string.IsNullOrEmpty(h.Product) ? "Corsair headset" : h.Product.Replace("CORSAIR ", "").Replace("Corsair ", ""), Kind = Kind.Headset };
        int st = r[4], level = r[2] & 0x7F;
        if (st == 0) { rd.Off = true; list.Add(rd); return; }
        if (st != 1 && st != 2 && st != 4 && st != 5) return;     // unknown status: ignore
        if (level > 100) return;
        rd.Charging = st == 4 || st == 5; rd.Percent = level; list.Add(rd);
    }


    // ----- Ajazz AJ-series mice on their 2.4G dock (3151:5007), from public notes (OpenMouse / ajazz-control-center): -----
    // SET_FEATURE {00, F7, 00...} (status poll) on page FFFF usage 2, wait ~30 ms, GET_FEATURE; the reply frame is 05 00 00 <battery %> 01 01 01 02.
    static bool rongyuanLogged;
    static void ReadRongyuan(HidInfo h, List<Reading> list)
    {
        if (h.Feat != 65) return;
        SafeFileHandle fh = Hid.CreateFile(h.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (fh.IsInvalid) fh = Hid.CreateFile(h.Path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (fh.IsInvalid) return;
        using (fh)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                var o = new byte[65]; o[1] = 0xF7;
                if (!Hid.HidD_SetFeature(fh, o, 65)) return;
                Thread.Sleep(40);
                var r = new byte[65];
                if (!Hid.HidD_GetFeature(fh, r, 65)) return;
                if (!rongyuanLogged) { rongyuanLogged = true; App.Log("ajazz dock reply: " + BitConverter.ToString(r, 0, 12)); }
                int pct = r[3];      // seen on real hardware: 00 00 00 <pct> 01 .. 01 02 (matches the Bluetooth level)
                if (pct > 0 && pct <= 100)
                {
                    list.Add(new Reading { Key = "ajazz-" + h.Pid.ToString("x4"), Name = "Ajazz mouse", Kind = Kind.Mouse, Percent = pct });
                    return;
                }
                Thread.Sleep(60);                                       // 0: not ready yet
            }
        }
    }

    // ----- Ajazz 2.4G dongle (0C45:FDFD, page FF60): order 0x20 = battery, reply byte 3 = percent (0 = unknown) -----
    static bool ajazzLogged;
    static void ReadAjazz(HidInfo h, List<Reading> list)
    {
        Chan ch = Hid.Open(h);
        var m = new byte[33];                       // [0] = report id 0, then 32 bytes: order, length, chunk, data..., checksum
        m[1] = 0x20; m[2] = 0x01; m[3] = 0x00; m[32] = (byte)(m[1] + m[2] + m[3]);
        byte[] r = ch.Transact(m, 800, x => x.Length >= 5);   // first report after the request
        if (!ajazzLogged) { ajazzLogged = true; App.Log("ajazz reply: " + (r == null ? "none" : BitConverter.ToString(r, 0, 12))); }
        if (r == null) return;
        int pct = r[4];
        if (pct < 0 || pct > 100) return;
        if (pct == 0) pct = -1;                  // 0 = the dongle doesn't know yet (the keyboard hasn't reported)
        list.Add(new Reading { Key = "ajazz-" + h.Pid.ToString("x4"), Name = h.Product != null && h.Product.Contains("Dongle") ? "Ajazz AK820 Pro" : (h.Product ?? "Ajazz"), Kind = Kind.Keyboard, Percent = pct });
    }
}

// ---------------- HID plumbing ----------------
class HidInfo { public string Path, Product; public ushort Vid, Pid, Page, Usage, In, Out, Feat; }

class Chan : IDisposable
{
    SafeFileHandle rh, wh; readonly int inLen, outLen;
    readonly BlockingCollection<byte[]> q = new BlockingCollection<byte[]>();
    public volatile bool Dead;

    public Chan(HidInfo h)
    {
        inLen = h.In; outLen = h.Out;
        rh = Hid.CreateFile(h.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        wh = Hid.CreateFile(h.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (rh.IsInvalid || wh.IsInvalid) { Dispose(); throw new Exception("open failed " + Marshal.GetLastWin32Error()); }
        new Thread(ReadLoop) { IsBackground = true }.Start();
    }

    void ReadLoop()
    {
        var buf = new byte[Math.Max(inLen, 20)];
        try
        {
            while (!Dead)
            {
                uint n;
                if (!Hid.ReadFile(rh, buf, (uint)inLen, out n, IntPtr.Zero)) break;
                if (n > 0) { var c = new byte[n]; Array.Copy(buf, c, (int)n); if (q.Count < 64) q.Add(c); }
            }
        }
        catch { }
        Dead = true;
    }

    public byte[] Transact(byte[] msg, int timeoutMs, Func<byte[], bool> match)
    {
        if (Dead) throw new Exception("reader stopped");
        byte[] tmp; while (q.TryTake(out tmp)) { }
        var o = new byte[outLen]; Array.Copy(msg, o, Math.Min(msg.Length, o.Length));
        uint w;
        if (!Hid.WriteFile(wh, o, (uint)outLen, out w, IntPtr.Zero)) throw new Exception("write failed " + Marshal.GetLastWin32Error());
        DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (true)
        {
            int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
            if (left <= 0) return null;
            byte[] r;
            if (!q.TryTake(out r, left)) return null;
            if (match(r)) return r;
        }
    }

    const byte SWID = 0x0E;
    // HID++ 2.0 request: long report to device idx, feature index fi, function fn. Returns the reply or the error reply; null on timeout.
    public byte[] Hidpp(byte idx, byte fi, int fn, int timeoutMs, params byte[] p)
    {
        var m = new byte[20]; m[0] = 0x11; m[1] = idx; m[2] = fi; m[3] = (byte)((fn << 4) | SWID);
        for (int i = 0; i < p.Length && i < 16; i++) m[4 + i] = p[i];
        byte fs = m[3];
        return Transact(m, timeoutMs, r => r.Length >= 7 && r[1] == idx && ((r[2] == fi && r[3] == fs) || (r[2] == 0xFF && r[3] == fi && r[4] == fs)));
    }

    public void Dispose()
    {
        Dead = true;
        if (rh != null) { try { Hid.CancelIoEx(rh, IntPtr.Zero); } catch { } rh.Dispose(); }
        if (wh != null) wh.Dispose();
    }
}

static class Hid
{
    static readonly Dictionary<string, Chan> chans = new Dictionary<string, Chan>();

    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr pp);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int len);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int len);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr pp);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr pp, out CAPS caps);
    [DllImport("hid.dll", CharSet = CharSet.Unicode)] static extern bool HidD_GetProductString(SafeFileHandle h, StringBuilder b, int len);
    [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int flags);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr di, ref Guid g, int i, ref IFD d);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref IFD d, IntPtr detail, int size, out int req, IntPtr di);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint d, uint f, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool ReadFile(SafeFileHandle h, byte[] b, uint n, out uint r, IntPtr o);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool WriteFile(SafeFileHandle h, byte[] b, uint n, out uint w, IntPtr o);
    [DllImport("kernel32.dll")] public static extern bool CancelIoEx(SafeFileHandle h, IntPtr o);
    [StructLayout(LayoutKind.Sequential)] struct CAPS { public ushort Usage, UsagePage, In, Out, Feat; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] R; public ushort a, b, c, d, e, f, g, h, i, j; }
    [StructLayout(LayoutKind.Sequential)] struct IFD { public int cb; public Guid C; public int F; public IntPtr R; }

    public static Chan Open(HidInfo h)
    {
        Chan c;
        if (chans.TryGetValue(h.Path, out c) && !c.Dead) return c;
        if (c != null) { c.Dispose(); chans.Remove(h.Path); }
        c = new Chan(h); chans[h.Path] = c; return c;
    }
    public static void Drop(string path) { Chan c; if (chans.TryGetValue(path, out c)) { c.Dispose(); chans.Remove(path); } }
    public static void CloseAll() { foreach (var c in chans.Values) c.Dispose(); chans.Clear(); }

    public static List<HidInfo> Enumerate(params ushort[] vids)
    {
        var res = new List<HidInfo>();
        Guid g; HidD_GetHidGuid(out g);
        IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
        try
        {
            var d = new IFD(); d.cb = Marshal.SizeOf(d);
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d); i++)
            {
                int req; SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out req, IntPtr.Zero);
                if (req <= 0) continue;
                IntPtr buf = Marshal.AllocHGlobal(req); string path = null;
                try { Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6); if (SetupDiGetDeviceInterfaceDetail(set, ref d, buf, req, out req, IntPtr.Zero)) path = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4)); }
                finally { Marshal.FreeHGlobal(buf); }
                if (path == null) continue;
                string lp = path.ToLowerInvariant();
                int vi = lp.IndexOf("vid_"), pi = lp.IndexOf("pid_");
                if (vi < 0 || pi < 0) continue;
                ushort vid = Convert.ToUInt16(lp.Substring(vi + 4, 4), 16), pid = Convert.ToUInt16(lp.Substring(pi + 4, 4), 16);
                if (Array.IndexOf(vids, vid) < 0) continue;
                // only the vendor collections we can talk to (cheap check on the path first: skip keyboards/mice "\kbd")
                if (lp.EndsWith("\\kbd")) continue;
                using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) continue;
                    IntPtr pp; if (!HidD_GetPreparsedData(h, out pp)) continue;
                    CAPS c; HidP_GetCaps(pp, out c); HidD_FreePreparsedData(pp);
                    if (c.UsagePage < 0xFF00 && !(vid == 0x1532 && c.Feat == 91)) continue;
                    var sb = new StringBuilder(128); HidD_GetProductString(h, sb, 256);
                    res.Add(new HidInfo { Path = path, Vid = vid, Pid = pid, Page = c.UsagePage, Usage = c.Usage, In = c.In, Out = c.Out, Feat = c.Feat, Product = sb.ToString() });
                }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return res;
    }
}

// ---------------- Bluetooth: the battery level Windows itself reads from any paired Bluetooth / BLE device ----------------
// DEVPKEY {104EA319-6EE2-4701-BD47-8DDBF425BBE5}, pid 2 (a byte, 0-100). Works for every brand, no vendor protocol involved.
// Windows keeps the last value of a device that is switched off, and puts it on a service node (e.g. "Hands-Free AG"),
// so the nodes of one device are grouped by Bluetooth address and "connected" is read from the device node itself.
static class Bluetooth
{
    [StructLayout(LayoutKind.Sequential)] struct DEVPROPKEY { public Guid fmtid; public uint pid; }
    [StructLayout(LayoutKind.Sequential)] struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public int DevInst; public IntPtr Reserved; }
    [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(IntPtr g, string enumerator, IntPtr w, int flags);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInfo(IntPtr set, int i, ref SP_DEVINFO_DATA d);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInstanceId(IntPtr set, ref SP_DEVINFO_DATA d, StringBuilder id, int size, out int req);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref SP_DEVINFO_DATA d, ref DEVPROPKEY k, out uint type, byte[] buf, int size, out int req, uint flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    static DEVPROPKEY Key(string g, uint pid) { return new DEVPROPKEY { fmtid = new Guid(g), pid = pid }; }
    static readonly DEVPROPKEY Battery = Key("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);
    static readonly DEVPROPKEY Connected = Key("83DA6326-97A6-4088-9453-A1923F573B29", 15);
    static readonly DEVPROPKEY FriendlyName = Key("A45C254E-DF1C-4EFD-8020-67D146A850E0", 14);
    static readonly DEVPROPKEY DeviceDesc = Key("A45C254E-DF1C-4EFD-8020-67D146A850E0", 2);
    static readonly DEVPROPKEY ClassName = Key("A45C254E-DF1C-4EFD-8020-67D146A850E0", 9);
    static readonly DEVPROPKEY Parent = Key("4340A6C5-93FA-4706-972C-7B648008A5A7", 8);
    static readonly DEVPROPKEY ClassOfDevice = Key("2BD67D8B-8BEB-48D5-87E0-6CDA3428040A", 10);

    class Node { public string Id, Name, Class, Mac; public bool? Conn; public int Batt; public uint Cod; public bool IsDev; }

    static string Str(IntPtr set, ref SP_DEVINFO_DATA d, DEVPROPKEY k)
    {
        var buf = new byte[512]; uint t; int req;
        if (!SetupDiGetDevicePropertyW(set, ref d, ref k, out t, buf, buf.Length, out req, 0) || t != 0x12) return null;   // DEVPROP_TYPE_STRING
        return Encoding.Unicode.GetString(buf, 0, Math.Max(0, Math.Min(buf.Length, req) - 2));
    }
    static byte[] Raw(IntPtr set, ref SP_DEVINFO_DATA d, DEVPROPKEY k)
    {
        var buf = new byte[8]; uint t; int req;
        return SetupDiGetDevicePropertyW(set, ref d, ref k, out t, buf, buf.Length, out req, 0) && req >= 1 ? buf : null;
    }

    // The Bluetooth address inside an instance id: the last 12-hex-digit token that isn't the Bluetooth base UUID tail.
    static string Mac(string id)
    {
        string mac = null;
        foreach (Match m in Regex.Matches(id ?? "", "(?<![0-9A-Fa-f])[0-9A-Fa-f]{12}(?![0-9A-Fa-f])"))
            if (!m.Value.Equals("00805F9B34FB", StringComparison.OrdinalIgnoreCase)) mac = m.Value.ToUpperInvariant();
        return mac;
    }

    public static void Read(List<Reading> list)
    {
        IntPtr set = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, 0x2 | 0x4);   // DIGCF_PRESENT | DIGCF_ALLCLASSES
        if (set == new IntPtr(-1)) return;
        var groups = new Dictionary<string, List<Node>>();
        try
        {
            var d = new SP_DEVINFO_DATA(); d.cbSize = Marshal.SizeOf(d);
            for (int i = 0; SetupDiEnumDeviceInfo(set, i, ref d); i++)
            {
                var id = new StringBuilder(260); int n;
                if (!SetupDiGetDeviceInstanceId(set, ref d, id, id.Capacity, out n)) continue;
                string sid = id.ToString();
                bool bth = sid.StartsWith("BTHENUM\\", StringComparison.OrdinalIgnoreCase) || sid.StartsWith("BTHLE\\", StringComparison.OrdinalIgnoreCase) || sid.StartsWith("BTHLEDEVICE\\", StringComparison.OrdinalIgnoreCase);
                bool hid = sid.StartsWith("HID\\{0000", StringComparison.OrdinalIgnoreCase);
                if (!bth && !hid) continue;
                string mac = Mac(sid);
                if (mac == null && hid) mac = Mac(Str(set, ref d, Parent));
                if (mac == null) continue;
                var node = new Node { Id = sid, Mac = mac, Class = Str(set, ref d, ClassName) ?? "", Name = Str(set, ref d, FriendlyName) ?? Str(set, ref d, DeviceDesc) ?? "" };
                node.IsDev = sid.StartsWith("BTHENUM\\DEV_", StringComparison.OrdinalIgnoreCase) || sid.StartsWith("BTHLE\\DEV_", StringComparison.OrdinalIgnoreCase);
                byte[] b = Raw(set, ref d, Battery); if (b != null) node.Batt = b[0];
                b = Raw(set, ref d, Connected); if (b != null) node.Conn = b[0] != 0;
                b = Raw(set, ref d, ClassOfDevice); if (b != null) { var cb = new byte[8]; uint t; int req; var ck = ClassOfDevice; if (SetupDiGetDevicePropertyW(set, ref d, ref ck, out t, cb, cb.Length, out req, 0) && t == 0x7 && req >= 4) node.Cod = BitConverter.ToUInt32(cb, 0); }
                List<Node> g;
                if (!groups.TryGetValue(mac, out g)) groups[mac] = g = new List<Node>();
                g.Add(node);
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }

        var seen = new HashSet<string>();
        foreach (var kv in groups)
        {
            Node dev = null, bat = null; bool anyTrue = false, anyFalse = false; uint cod = 0; bool mouse = false, kbd = false;
            foreach (Node n in kv.Value)
            {
                if (n.IsDev) dev = n;
                if (n.Batt > 0 && n.Batt <= 100 && bat == null) bat = n;
                if (n.Conn == true) anyTrue = true; else if (n.Conn == false) anyFalse = true;
                if (n.Cod != 0) cod = n.Cod;
                if (n.Class == "Mouse") mouse = true; else if (n.Class == "Keyboard") kbd = true;
            }
            if (bat == null) continue;
            bool? conn = dev != null && dev.Conn.HasValue ? dev.Conn : anyTrue ? (bool?)true : anyFalse ? (bool?)false : null;
            string name = dev != null && dev.Name != "" ? dev.Name : bat.Name;
            if (App.LogSink != null) App.Log("bluetooth: '" + name + "' battery " + bat.Batt + "%, connected: " + (conn.HasValue ? conn.ToString() : "unknown") + ", nodes " + kv.Value.Count + (conn == false ? " -> hidden" : ""));
            if (conn == false) continue;                    // switched off or out of range: Windows still holds its last value
            if (name == "") name = "Bluetooth device";
            string key = "bt-" + Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            if (key.Length > 32) key = key.Substring(0, 32);
            if (!seen.Add(key)) continue;
            Kind kind = Kind.Other;
            if (cod != 0)
            {
                uint major = (cod >> 8) & 0x1F;
                if (major == 4) kind = Kind.Headset;
                else if (major == 5) { uint k = (cod >> 6) & 3; kind = k == 2 ? Kind.Mouse : k == 0 ? Kind.Other : Kind.Keyboard; }
            }
            if (kind == Kind.Other) kind = mouse ? Kind.Mouse : kbd ? Kind.Keyboard : Guess(name);
            list.Add(new Reading { Key = key, Name = name, Kind = kind, Percent = bat.Batt, Path = "bt:" + kv.Key });
        }
    }

    static Kind Guess(string n)
    {
        n = n.ToLowerInvariant();
        if (Regex.IsMatch(n, "keyboard|keys|keychron|\\bkb\\b|k[0-9]{2,3}\\b|\\bak[0-9]{3}")) return Kind.Keyboard;
        if (Regex.IsMatch(n, "headset|headphone|headphones|buds|airpods|arctis|earbud|earphone|pods|wh-|wf-|cloud|kraken|blackshark|tune|jbl")) return Kind.Headset;
        if (Regex.IsMatch(n, "mouse|mice|mx |mx$|viper|deathadder|basilisk|pulsar|superlight|g pro|lift|anywhere|master|\\baj[0-9]{3}")) return Kind.Mouse;
        return Kind.Other;
    }
}
