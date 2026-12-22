using System;
using System.Collections.Generic;
using System.Threading;

namespace BatteryLevel
{
    /// <summary>
    /// 被动监听：只读打开设备的厂商自定义 HID 通道，解析接收器主动上报的电量帧。
    /// 不向设备发送任何数据。
    ///
    /// 已知帧格式：
    ///   AA 55 CC 33 FD [电量%] [状态] 00 …         矽力 Shinetek 等方案的接收器，如雷神 ML7，约每 10 秒一次（不分品牌）
    ///   07 [连接] … [7]状态 [8]电量% / BB B0 … [5]状态 [6]电量%      雷柏 VT 系列（24AE）
    ///   03 [型号] 40|41 [状态] [电量]                Xenta 接收器：Attack Shark X 系列、多彩 M900 Pro、英菲克等（1D57），约每 2 秒一次
    /// </summary>
    static class PassiveHid
    {
        /// <summary>收到的电量有变化时触发（在监听线程上）。</summary>
        public static event Action Changed;

        static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);   // 超过 5 分钟未上报视为离线
        static readonly object sync = new object();
        static readonly Dictionary<string, Listener> listeners = new Dictionary<string, Listener>(StringComparer.OrdinalIgnoreCase);

        internal sealed class Listener
        {
            public HidInfo Info;
            public volatile bool Stop, Dead;
            public int Level = -1;
            public bool Charging;
            public string Name;                  // 上报帧里带有型号时使用
            public string Model;                 // 型号标识，用来把数据线与接收器对应起来
            public bool Cable;                   // 设备经数据线直连
            public bool Stale;                   // 充电期间读不到实时电量，Level 是充电前的读数
            public int Pending = -1;             // 需要连续两帧一致才采信时，记录上一帧
            public DateTime Updated;

            /// <summary>采用一帧数据；返回显示内容是否有变化。</summary>
            public bool Accept(Frame f)
            {
                if (f.Confirm && Pending != f.Level) { Pending = f.Level; return false; }
                // 充电中但电量未知时沿用之前的读数；充电帧里的电量若停在插线那一刻，也只在没有读数时使用
                int level = f.Stale && Level > 0 ? Level : f.Level;
                bool changed = Level != level || Charging != f.Charging || Stale != f.Stale;
                Level = level;
                Charging = f.Charging;
                Stale = f.Stale;
                Name = f.Name;
                Model = f.Model;
                Updated = DateTime.UtcNow;
                return changed;
            }
        }

        /// <param name="merged">返回因与数据线合并而不再单独列出的接收器，避免它们又被“自动发现”列出。</param>
        public static void Read(List<HidInfo> all, List<DeviceBattery> output, HashSet<Guid> handled, HashSet<Guid> merged)
        {
            var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            lock (sync)
            {
                foreach (var h in all)
                {
                    if (!IsCandidate(h) || handled.Contains(h.Container)) continue;
                    present.Add(h.Path);
                    Listener l;
                    if (listeners.TryGetValue(h.Path, out l) && !l.Dead) continue;
                    l = new Listener();
                    l.Info = h;
                    l.Cable = IsCable(h);
                    if (IsRapoo(h)) l.Model = RapooModel(h);      // 雷柏由产品 ID 就能确定型号，不必等第一次上报
                    listeners[h.Path] = l;
                    var t = new Thread(Run);
                    t.IsBackground = true;
                    t.Name = "PassiveHid";
                    t.Start(l);
                }

                // 设备已拔出：停止对应的监听线程
                var gone = new List<string>();
                foreach (var kv in listeners)
                    if (!present.Contains(kv.Key)) { kv.Value.Stop = true; gone.Add(kv.Key); }
                foreach (var k in gone) listeners.Remove(k);

                Publish(new List<Listener>(listeners.Values), all, output, merged);
            }
        }

        internal static void Publish(List<Listener> listeners, List<HidInfo> all, List<DeviceBattery> output, HashSet<Guid> merged)
        {
            Predicate<Listener> live = l => l.Updated != DateTime.MinValue && DateTime.UtcNow - l.Updated <= MaxAge;
            var hidden = new HashSet<Listener>();
            foreach (var c in listeners)
            {
                // 同一只鼠标插线后，数据线与接收器都会上报：只显示数据线，必要时借用接收器最后读到的电量
                if (!c.Cable || c.Model == null || !live(c)) continue;
                foreach (var r in listeners)
                {
                    if (r.Cable || r.Info.Container == c.Info.Container) continue;
                    // Xenta 的型号要等上报才知道：从未上报过的接收器视为闲置，归到这根数据线
                    bool idleXenta = r.Model == null && r.Updated == DateTime.MinValue && IsXenta(r.Info) && IsXenta(c.Info);
                    if (r.Model != c.Model && !idleXenta) continue;
                    if (r.Level > 0 && (c.Level <= 0 || c.Stale)) c.Level = r.Level;
                    hidden.Add(r);
                    merged.Add(r.Info.Container);
                }
            }

            var done = new HashSet<Guid>();
            foreach (var l in listeners)
            {
                if (l.Level <= 0 || !live(l) || hidden.Contains(l)) continue;
                if (!done.Add(l.Info.Container)) continue;
                var d = new DeviceBattery();
                d.Id = "pv:" + l.Info.Container;
                d.Container = l.Info.Container;
                d.Kind = Hid.KindFromCollections(all, l.Info.Container, null);
                d.Name = l.Name ?? NameFor(l.Info, d.Kind);
                d.Level = l.Level;
                d.Charging = l.Charging;
                d.StaleLevel = l.Stale;
                d.Connection = "2.4G 接收器";
                output.Add(d);
            }
        }

        public static int ListenerCount { get { lock (sync) return listeners.Count; } }

        /// <summary>
        /// 诊断用：只读监听所有厂商自定义通道 seconds 秒，记录收到的原始数据。
        /// 用于为其他品牌的接收器分析电量帧格式。
        /// </summary>
        public static List<string> Sniff(int seconds)
        {
            var log = new List<string>();
            var t0 = DateTime.Now;
            var stop = false;
            var threads = new List<Thread>();
            foreach (var h in Hid.EnumerateUsb())
            {
                if (h.UsagePage < 0xFF00 || h.InLen <= 0) continue;
                var info = h;
                string tag = string.Format("{0:X4}:{1:X4} {2:X4}:{3:X4}", info.Vid, info.Pid, info.UsagePage, info.Usage);
                lock (log) log.Add("监听 " + tag + "  " + (Hid.GetProduct(info.Path) ?? ""));
                var t = new Thread(delegate ()
                {
                    try
                    {
                        using (var ch = HidChannel.Open(info, true))
                        {
                            if (ch == null) { lock (log) log.Add("无法打开 " + tag); return; }
                            while (!stop)
                            {
                                if (!ch.BeginRead()) return;
                                if (Native.WaitForSingleObject(ch.ReadEvent, 500) != 0) continue;
                                var r = ch.EndRead();
                                if (r == null) return;
                                lock (log) log.Add(string.Format("{0,7:F2}s {1}  {2}", (DateTime.Now - t0).TotalSeconds, tag, BitConverter.ToString(r)));
                            }
                        }
                    }
                    catch { }
                });
                t.IsBackground = true;
                t.Start();
                threads.Add(t);
            }
            Thread.Sleep(seconds * 1000);
            stop = true;
            foreach (var t in threads) t.Join(1500);
            lock (log) return new List<string>(log);
        }

        static bool IsCandidate(HidInfo h)
        {
            return (h.UsagePage >= 0xFF00 && h.InLen >= 8) || IsRapoo(h) || IsXenta(h);
        }

        static bool IsRapoo(HidInfo h)
        {
            return h.Vid == 0x24AE && h.Is(0xFF00, 0x0002) && (h.InLen >= 9 || (h.InLen == 7 && Vendors.In(h.Pid, rapooLegacy)));
        }

        // 确认使用 7 字节 BB B0 帧的雷柏型号；其他采用同类芯片的固件里，这些字节另有含义
        static readonly ushort[] rapooLegacy = { 0x1215, 0x4415, 0x1233, 0x4433, 0x1244, 0x185A, 0x1200 };

        // 雷柏：数据线 PID → 对应接收器 PID
        static readonly Dictionary<ushort, ushort> rapooCables = new Dictionary<ushort, ushort>
        {
            { 0x4610, 0x1410 }, { 0x4620, 0x1420 }, { 0x4615, 0x1415 }, { 0x4644, 0x1444 }, { 0x4622, 0x1422 }, { 0x4623, 0x1423 },
            { 0x4612, 0x1412 }, { 0x4617, 0x1417 }, { 0x4B06, 0x1B06 }, { 0x4611, 0x1411 }, { 0x4621, 0x1421 }, { 0x4613, 0x1413 },
            { 0x4616, 0x1416 }, { 0x4614, 0x1414 }, { 0x4618, 0x1418 }, { 0x4415, 0x1215 }, { 0x4433, 0x1233 }
        };

        internal static bool IsCable(HidInfo h)
        {
            return h.Vid == 0x24AE ? rapooCables.ContainsKey(h.Pid) : h.Vid == 0x1D57 && Vendors.In(h.Pid, 0xFA55, 0x2155, 0x2015);
        }

        static bool IsXenta(HidInfo h)
        {
            if (h.Vid != 0x1D57 || !Vendors.In(h.Pid, 0xFA60, 0xFA61, 0xFA65, 0xFA55, 0x2155, 0x2015) || h.InLen < 5) return false;
            return h.UsagePage == 0x000A || (h.Pid == 0xFA65 && h.Is(0xFF00, 0x0001) && h.InLen == 5);
        }

        static string NameFor(HidInfo h, DeviceKind kind)
        {
            var p = Hid.GetProduct(h.Path);
            if (!string.IsNullOrEmpty(p) && p.IndexOf("Composite", StringComparison.OrdinalIgnoreCase) < 0
                && !p.Equals("USB Receiver", StringComparison.OrdinalIgnoreCase))
                return p;
            switch (kind)
            {
                case DeviceKind.Mouse: return "无线鼠标";
                case DeviceKind.Keyboard: return "无线键盘";
                default: return "无线设备";
            }
        }

        static void Run(object state)
        {
            var l = (Listener)state;
            try
            {
                using (var ch = HidChannel.Open(l.Info, true))
                {
                    if (ch == null) return;
                    while (!l.Stop)
                    {
                        if (!ch.BeginRead()) return;
                        if (Native.WaitForSingleObject(ch.ReadEvent, 1000) != 0) continue;
                        var r = ch.EndRead();
                        if (r == null) return;            // 设备已断开
                        var f = Decode(l.Info, r);
                        if (f == null) continue;
                        bool changed;
                        lock (sync) changed = l.Accept(f);
                        if (changed)
                        {
                            var h = Changed;
                            if (h != null) h();
                        }
                    }
                }
            }
            catch { }
            finally { l.Dead = true; }
        }

        public sealed class Frame
        {
            public int Level;                    // -1：正在充电，电量未知
            public bool Charging, Confirm, Stale;
            public string Name, Model;
        }

        static readonly Dictionary<byte, string> xentaModels = new Dictionary<byte, string>
        {
            { 0x73, "英菲克 IN10R MAX" }, { 0x74, "英菲克 IN10 MAX" }, { 0x3D, "多彩 M900 Pro" }, { 0x30, "多彩 M900 Pro" }, { 0x50, "多彩 M900 Pro" },
            { 0x55, "Attack Shark X11" }, { 0x07, "Attack Shark X11 SE" }, { 0xBE, "Attack Shark X11 Pro" }, { 0x02, "Attack Shark X8 SE" },
            { 0x06, "Attack Shark X8 Plus" }, { 0x08, "Attack Shark X8 Pro" }, { 0x4E, "Attack Shark X3 Max" }, { 0xE5, "Attack Shark V3 Pro" },
            { 0x24, "Attack Shark V6" }, { 0x47, "IO Nova SE" }, { 0x10, "Attack Shark X6 / R1" }, { 0xB3, "Press Play Atlas" }
        };

        /// <summary>解析一帧上报数据；不是电量帧时返回 null。雷柏与 Xenta 的格式较短，只对对应厂商的设备启用。</summary>
        public static Frame Decode(HidInfo h, byte[] r)
        {
            int level;
            if (TryDecode(r, out level)) return new Frame { Level = level };
            if (IsRapoo(h))
            {
                int state, v;
                if (r.Length >= 9 && r[0] == 0x07 && (r[1] & 0x0F) <= 2) { state = r[7]; v = r[8]; }
                else if (r.Length == 7 && r[0] == 0xBB && r[1] == 0xB0)
                {
                    state = r[5]; v = r[6];
                    if (state == 2 && v == 0x7F) return new Frame { Level = -1, Charging = true, Stale = true, Model = RapooModel(h) };   // 充电中，电量未知
                }
                else return null;
                if ((state != 1 && state != 2) || v < 1 || v > 100) return null;
                return new Frame { Level = v, Charging = state == 2, Model = RapooModel(h) };
            }
            if (IsXenta(h) && r.Length >= 5 && r[0] == 0x03 && (r[2] == 0x40 || r[2] == 0x41))
            {
                string name;
                if (!xentaModels.TryGetValue(r[1], out name)) { if (r[1] == 0) return null; }   // 型号 00 的电量编码不同，不解析
                bool tens = r[1] == 0x10 || r[1] == 0xB3;      // 这两种型号以 10% 为单位
                bool cable = IsCable(h), full = r[3] == 0x02 && !cable;      // 状态：1 使用中，2 已充满，3 充电中
                int v = full ? 100 : tens ? r[4] * 10 : r[4];
                if (r[3] < 1 || r[3] > 3 || v < 1 || v > 100) return null;
                // 接通电源后，电量字节停在插线那一刻不再变化；只有多彩 M900 Pro（FA65）与 IO Nova SE 的数据线会继续更新
                bool live = h.Pid == 0x2015 || (h.Pid == 0xFA65 && (r[1] == 0x30 || r[1] == 0x50));
                bool charging = cable || r[3] != 0x01;
                // 刚连上时会先误报一次 100%，因此要求连续两帧一致
                return new Frame { Level = v, Charging = charging, Stale = charging && !full && !live, Confirm = true, Name = name, Model = name ?? "Xenta " + r[1].ToString("X2") };
            }
            return null;
        }

        static string RapooModel(HidInfo h)
        {
            ushort receiver;
            return "Rapoo " + (rapooCables.TryGetValue(h.Pid, out receiver) ? receiver : h.Pid).ToString("X4");
        }

        /// <summary>识别不分品牌的电量帧格式。r[0] 为报告 ID。</summary>
        public static bool TryDecode(byte[] r, out int level)
        {
            level = -1;
            for (int o = 0; o <= 1 && o + 6 < r.Length; o++)
            {
                if (r[o] == 0xAA && r[o + 1] == 0x55 && r[o + 2] == 0xCC && r[o + 3] == 0x33 && r[o + 4] == 0xFD)
                {
                    int v = r[o + 5];
                    if (v >= 1 && v <= 100) { level = v; return true; }
                    return false;
                }
            }
            return false;
        }
    }
}
