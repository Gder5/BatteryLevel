using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace BatteryLevel
{
    /// <summary>
    /// 各设备的电量变化记录，用来画曲线和估算剩余使用时间。只保存在本机：
    /// %LOCALAPPDATA%\BatteryLevel\history.txt，保留 30 天。所有方法都在界面线程调用。
    /// </summary>
    static class History
    {
        /// <summary>设备持续在线且电量不变的一段时间。时间为 Unix 秒。</summary>
        public sealed class Segment
        {
            public long Start, End;
            public int Level;
            public bool Charging;
        }

        /// <summary>由记录得出的结论；未知的项为负数或 0。</summary>
        public sealed class Summary
        {
            public double HoursLeft = -1;      // 按在线时间计算还能用多久
            public double DropPerHour = -1;    // 平均每小时耗电
            public long LastCharge;            // 上次充电结束的时间
        }

        const int GapSec = 180;                // 每 60 秒刷新一次，超过这个间隔视为中途离线
        const long KeepSec = 30L * 86400, LearnSec = 14L * 86400;
        const int MaxSegments = 800, SaveEverySec = 600;
        const int Jitter = 2;                  // 由电压换算的电量会小幅回升，不当作充电

        internal static string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"BatteryLevel\history.txt");

        static readonly Dictionary<string, List<Segment>> all = new Dictionary<string, List<Segment>>(StringComparer.OrdinalIgnoreCase);
        static readonly List<Segment> none = new List<Segment>();
        static long savedAt;
        static bool dirty;

        public static long Unix(DateTime local) { return (long)(local.ToUniversalTime() - new DateTime(1970, 1, 1)).TotalSeconds; }

        public static DateTime Local(long unix) { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(unix).ToLocalTime(); }

        public static List<Segment> Get(DeviceBattery d)
        {
            List<Segment> s;
            return all.TryGetValue(HiddenDevices.KeyOf(d), out s) ? s : none;
        }

        public static void Record(List<DeviceBattery> list, long now)
        {
            foreach (var d in list)
            {
                if (!d.HasBattery || d.StaleLevel) continue;
                var key = HiddenDevices.KeyOf(d);
                List<Segment> s;
                if (!all.TryGetValue(key, out s)) all[key] = s = new List<Segment>();
                s.RemoveAll(x => x.Start > now);                       // 系统时间被调早
                var last = s.Count > 0 ? s[s.Count - 1] : null;
                bool online = last != null && now - last.End <= GapSec;
                if (online) last.End = now;
                if (!online || last.Level != d.Level || last.Charging != d.Charging)
                    s.Add(new Segment { Start = now, End = now, Level = d.Level, Charging = d.Charging });
                if (s.Count > MaxSegments) s.RemoveRange(0, s.Count - MaxSegments);
                dirty = true;
            }
            if (savedAt == 0) savedAt = now;
            if (now - savedAt >= SaveEverySec || now < savedAt) Save(now);
        }

        public static Summary Summarize(DeviceBattery d, long now)
        {
            var r = new Summary();
            int low = -1;                      // 本次放电到达过的最低电量，-1 表示还没有开始
            bool edge = false;                 // 是否已知到达 low 的准确时刻
            long acc = 0, active = 0;
            int drop = 0;
            Segment prev = null;
            foreach (var s in Get(d))
            {
                bool rise = low >= 0 && s.Level > low + Jitter;
                if (s.Charging) r.LastCharge = s.End;
                else if (rise) r.LastCharge = s.Start;
                if (s.Charging) { low = -1; edge = false; acc = 0; }
                else if (low < 0 || rise) { low = s.Level; edge = false; acc = 0; }
                else if (s.Level < low)
                {
                    // 只统计在线期间发生的下降；离线期间的下降不知道用了多久
                    bool seen = prev != null && prev.End == s.Start;
                    if (seen && edge && s.Start >= now - LearnSec) { drop += low - s.Level; active += acc; }
                    low = s.Level;
                    edge = seen;
                    acc = s.End - s.Start;
                }
                else acc += s.End - s.Start;
                prev = s;
            }
            if (drop < 3 || active < 1800) return r;     // 数据太少，不给出估算
            double perPercent = active / (double)drop;
            r.DropPerHour = 3600 / perPercent;
            if (!d.Charging && d.HasBattery)
            {
                double full = d.Level * perPercent;
                r.HoursLeft = Math.Max(full / 2, full - (edge ? acc : 0)) / 3600;
            }
            return r;
        }

        public static void Load(long now)
        {
            all.Clear();
            savedAt = now;
            dirty = false;
            try
            {
                if (!File.Exists(FilePath)) return;
                List<Segment> cur = null;
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    if (line.StartsWith("#")) { all[line.Substring(1)] = cur = new List<Segment>(); continue; }
                    var p = line.Split(' ');
                    var s = new Segment();
                    if (cur == null || p.Length != 4 || !long.TryParse(p[0], out s.Start) || !long.TryParse(p[1], out s.End)
                        || !int.TryParse(p[2], out s.Level) || s.Level < 0 || s.Level > 100 || s.End < s.Start) continue;
                    if (cur.Count > 0 && s.Start < cur[cur.Count - 1].End) continue;
                    s.Charging = p[3] == "1";
                    cur.Add(s);
                }
            }
            catch { }
        }

        public static void Save(long now)
        {
            savedAt = now;
            if (!dirty) return;
            dirty = false;
            try
            {
                var sb = new StringBuilder();
                foreach (var kv in all)
                {
                    kv.Value.RemoveAll(s => s.End < now - KeepSec);
                    if (kv.Value.Count == 0) continue;
                    sb.Append('#').Append(kv.Key).Append('\n');
                    foreach (var s in kv.Value)
                        sb.AppendFormat(CultureInfo.InvariantCulture, "{0} {1} {2} {3}\n", s.Start, s.End, s.Level, s.Charging ? 1 : 0);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                // 先写临时文件再替换，中途断电也不会损坏已有记录
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch { }
        }

        // ───────── 供界面显示的文字 ─────────

        public static string HoursText(double h)
        {
            if (h < 0) return null;
            if (h < 1) return "不到 1 小时";
            int n = h < 100 ? (int)Math.Round(h) : (int)Math.Round(h / 10) * 10;
            return "约 " + n + " 小时";
        }

        /// <summary>如“今天 09:20”“昨天 21:30”“12-18 08:00”。</summary>
        public static string TimeText(long unix, DateTime now)
        {
            var t = Local(unix);
            var days = (now.Date - t.Date).Days;
            string day = days == 0 ? "今天" : days == 1 ? "昨天" : t.ToString("MM-dd");
            return day + " " + t.ToString("HH:mm");
        }
    }
}
