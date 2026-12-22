using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace BatteryLevel
{
    /// <summary>
    /// 一个 HID 集合的收发口。报告一律使用 Windows 原始格式：r[0] 是报告 ID（无编号的报告为 0）。
    /// 写入时按设备声明的长度自动补零。
    /// </summary>
    abstract class HidPort : IDisposable
    {
        /// <summary>打开方式；替换它即可用模拟设备测试协议代码。</summary>
        public static Func<HidInfo, HidPort> Open = delegate (HidInfo i) { return new UsbPort(i); };

        public readonly HidInfo Info;
        protected HidPort(HidInfo info) { Info = info; }

        /// <summary>提前开始接收：查询从一个集合发出、应答从另一个集合返回时，须先打开应答端。</summary>
        public abstract bool Listen();
        protected abstract bool WriteRaw(byte[] report);
        protected abstract byte[] ReadRaw(int timeoutMs);
        protected abstract bool SetFeatureRaw(byte[] report);
        protected abstract bool GetFeatureRaw(byte[] report);
        protected abstract bool GetInputRaw(byte[] report);
        public abstract void Dispose();

        static byte[] Pad(byte[] data, int len)
        {
            if (len <= 0 || data.Length > len) return null;
            var b = new byte[len];
            Array.Copy(data, b, data.Length);
            return b;
        }

        public bool Write(params byte[] report)
        {
            var b = Pad(report, Info.OutLen);
            return b != null && WriteRaw(b);
        }

        public bool SetFeature(params byte[] report)
        {
            var b = Pad(report, Info.FeatLen);
            return b != null && SetFeatureRaw(b);
        }

        public byte[] GetFeature(byte id)
        {
            var b = Pad(new[] { id }, Info.FeatLen);
            return b != null && GetFeatureRaw(b) ? b : null;
        }

        public byte[] GetInput(byte id)
        {
            var b = Pad(new[] { id }, Info.InLen);
            return b != null && GetInputRaw(b) ? b : null;
        }

        /// <summary>在限定时间内等待符合条件的输入报告，其他报告直接跳过。</summary>
        public byte[] WaitFor(int timeoutMs, Func<byte[], bool> match)
        {
            int start = Environment.TickCount;
            while (true)
            {
                int left = timeoutMs - (Environment.TickCount - start);
                if (left <= 0) return null;
                var r = ReadRaw(left);
                if (r == null) return null;
                if (match(r)) return r;
            }
        }

        /// <summary>发送一条查询并等待对应的应答。</summary>
        public byte[] Ask(int timeoutMs, Func<byte[], bool> match, params byte[] report)
        {
            return Write(report) ? WaitFor(timeoutMs, match) : null;
        }
    }

    sealed class UsbPort : HidPort
    {
        HidChannel ch;
        bool writable;
        SafeFileHandle query;

        public UsbPort(HidInfo info) : base(info) { }

        bool OpenChannel(bool write)
        {
            if (ch != null && (writable || !write)) return true;
            if (ch != null) { ch.Dispose(); ch = null; }
            ch = HidChannel.Open(Info, !write);
            writable = write;
            return ch != null;
        }

        SafeFileHandle Query
        {
            get
            {
                if (query == null) query = Hid.OpenQuery(Info.Path);
                return query;
            }
        }

        public override bool Listen() { return OpenChannel(false) && ch.BeginRead(); }
        protected override bool WriteRaw(byte[] b) { return OpenChannel(true) && ch.Write(b, 1000); }

        protected override byte[] ReadRaw(int ms)
        {
            if (Info.InLen <= 0 || !OpenChannel(false) || !ch.BeginRead()) return null;
            return Native.WaitForSingleObject(ch.ReadEvent, (uint)ms) == 0 ? ch.EndRead() : null;
        }

        protected override bool SetFeatureRaw(byte[] b) { return !Query.IsInvalid && Native.HidD_SetFeature(Query, b, b.Length); }
        protected override bool GetFeatureRaw(byte[] b) { return !Query.IsInvalid && Native.HidD_GetFeature(Query, b, b.Length); }
        protected override bool GetInputRaw(byte[] b) { return OpenChannel(true) && ch.GetInput(b); }

        public override void Dispose()
        {
            if (ch != null) ch.Dispose();
            if (query != null) query.Dispose();
        }
    }

    /// <summary>一次查询得到的电量。</summary>
    sealed class Reading
    {
        public int Level;            // -1：正在充电，电量未知
        public bool Charging;
        public bool Stale;           // 充电期间读不到实时电量，Level 是充电前的读数
        public bool? Wired;          // null：根据产品名称推断
        public string Name;          // null：使用产品名称
        public DeviceKind? Kind;     // null：根据集合类型推断
        public string Sub = "";      // 一个接收器带多个设备时用来区分
        public string Model;         // 型号标识，用于判断数据线与接收器是否属于同一只鼠标；null：取 Name（泛称除外）
        public string Family;        // 型号不明时的协议家族，只用来判断设备是否刚从接收器换到数据线
        public DateTime At;          // 读取时间
        public bool Fresh;           // 最近一次查询读到的（而非休眠期间保留的旧值）
    }

    /// <summary>同一个物理设备/接收器的全部 HID 集合，以及本次查询的结果。</summary>
    sealed class VendorGroup
    {
        public readonly string Key;
        public readonly List<HidInfo> Hids = new List<HidInfo>();
        public readonly List<Reading> Readings = new List<Reading>();
        public bool Offline;         // 接收器明确表示设备未连接/已关机
        public bool JustSeen;        // 程序运行期间刚出现（刚插入，或刚点过“重新获取”）
        public string Model, Family; // 含义同 Reading；查询没有得到读数时也要设置，用来认出闲置的接收器
        public int RetryMs;          // 大于 0：本次读数不可信，过这么久后重新查询
        string product;
        bool productRead;

        public VendorGroup(string key) { Key = key; }
        public HidInfo First { get { return Hids[0]; } }
        public ushort Vid { get { return Hids[0].Vid; } }
        public ushort Pid { get { return Hids[0].Pid; } }

        /// <summary>设备自报的产品名称，可能为空字符串。</summary>
        public string Product
        {
            get
            {
                if (productRead) return product;
                productRead = true;
                product = "";
                foreach (var h in Hids)
                {
                    var p = Hid.GetProduct(h.Path);
                    if (!string.IsNullOrEmpty(p)) { product = p; break; }
                }
                return product;
            }
        }

        public bool Has(Func<HidInfo, bool> match) { return Find(match) != null; }

        public HidInfo Find(Func<HidInfo, bool> match)
        {
            foreach (var h in Hids) if (match(h)) return h;
            return null;
        }

        public Reading Add(int level, bool charging)
        {
            var r = new Reading();
            r.Level = Math.Min(100, level);
            r.Charging = charging;
            if (level > 0) Readings.Add(r);   // 0 几乎总是“设备休眠/未连接”，不是真的没电
            return r;
        }

        /// <summary>设备表示正在充电，但没有给出可用的电量：沿用充电前的读数。</summary>
        public Reading AddCharging()
        {
            var r = new Reading { Level = -1, Charging = true, Stale = true };
            Readings.Add(r);
            return r;
        }
    }

    /// <summary>
    /// 一种厂商协议。Match 只认已知的 VID/PID 与集合特征；Query 只发送读取电量所需的查询指令。
    /// Query 返回 true 表示设备使用该协议（即使此刻休眠、没有电量），不再尝试其他协议。
    /// </summary>
    sealed class VendorDriver
    {
        public readonly string Name;
        public readonly Func<HidInfo, VendorGroup, bool> Match;
        public readonly Func<HidInfo, VendorGroup, bool> Query;
        public int MinIntervalSec = 5;   // 两次查询之间的最短间隔，避免连续触发刷新时频繁打扰设备
        public bool Gentle;              // 查询会干扰配对或连接的设备：插入后先等待，失败后逐次延长间隔，“重新获取”也不提前

        public VendorDriver(string name, Func<HidInfo, VendorGroup, bool> match, Func<HidInfo, VendorGroup, bool> query)
        {
            Name = name; Match = match; Query = query;
        }
    }

    /// <summary>按 VID/PID 把设备分派给对应的厂商协议，不同设备并行查询。</summary>
    static class Vendors
    {
        /// <summary>无线设备休眠后不再应答；这段时间内继续显示最后一次读到的电量。</summary>
        static readonly TimeSpan KeepAsleep = TimeSpan.FromMinutes(10);
        const int GentleSettleSec = 15, GentleBackoffSec = 120, GentleBackoffMaxSec = 1800;

        /// <summary>某个设备需要稍后重新查询时触发（在线程池线程上）。</summary>
        public static event Action RetryDue;

        /// <summary>当前时间；替换它即可测试与时间有关的逻辑。</summary>
        internal static Func<DateTime> Clock = () => DateTime.UtcNow;

        static readonly List<VendorDriver> drivers = CreateDrivers();
        static readonly object sync = new object();
        static readonly Dictionary<string, State> states = new Dictionary<string, State>();

        sealed class State
        {
            public List<Reading> Last = new List<Reading>();
            public DateTime SeenAt, NotBefore;    // 首次出现的时间；下一次允许查询的时间
            public bool Gentle;
            public int Failures;
            public string Model, Family;
        }

        static bool running;     // 程序启动后的第一次读取已完成：此后出现的设备才是刚插入的

        static List<VendorDriver> CreateDrivers()
        {
            var list = new List<VendorDriver>();
            SteelSeries.Register(list);
            Corsair.Register(list);
            HyperX.Register(list);
            AsusRog.Register(list);
            Headsets.Register(list);
            Mice.Register(list);
            Keyboards.Register(list);
            Gamepads.Register(list);
            return list;
        }

        public static void ClearCache()
        {
            lock (sync)
                foreach (var k in new List<string>(states.Keys)) if (!states[k].Gentle) states.Remove(k);
        }

        static List<VendorDriver> DriversFor(VendorGroup g)
        {
            var list = new List<VendorDriver>();
            foreach (var d in drivers)
                foreach (var h in g.Hids)
                    if (d.Match(h, g)) { list.Add(d); break; }
            return list;
        }

        /// <summary>诊断用：该设备会用哪种协议读取。</summary>
        public static string Describe(HidInfo h, List<HidInfo> all)
        {
            foreach (var g in Group(all).Values)
            {
                if (!g.Hids.Contains(h)) continue;
                foreach (var d in drivers) if (d.Match(h, g)) return d.Name;
            }
            return null;
        }

        static Dictionary<string, VendorGroup> Group(List<HidInfo> all)
        {
            var groups = new Dictionary<string, VendorGroup>();
            foreach (var h in all)
            {
                string key = string.Format("{0}|{1:X4}{2:X4}", h.Container, h.Vid, h.Pid);
                VendorGroup g;
                if (!groups.TryGetValue(key, out g)) groups[key] = g = new VendorGroup(key);
                g.Hids.Add(h);
            }
            return groups;
        }

        public static void Read(List<HidInfo> all, List<DeviceBattery> output, HashSet<Guid> handled)
        {
            var work = new List<VendorGroup>();
            var threads = new List<Thread>();
            foreach (var g in Group(all).Values)
            {
                var ds = DriversFor(g);
                if (ds.Count == 0) continue;
                work.Add(g);
                var grp = g;
                var t = new Thread(delegate () { try { Poll(grp, ds); } catch { } });
                t.IsBackground = true;
                t.Start();
                threads.Add(t);
            }
            foreach (var t in threads) t.Join();

            var now = Clock();
            lock (sync)
            {
                running = true;
                var present = new HashSet<string>();
                foreach (var g in work) present.Add(g.Key);
                foreach (var k in new List<string>(states.Keys)) if (!present.Contains(k)) states.Remove(k);

                var items = new List<Item>();
                foreach (var g in work)
                {
                    State s;
                    if (!states.TryGetValue(g.Key, out s)) continue;
                    foreach (var r in s.Last)
                        items.Add(new Item { Group = g, State = s, Reading = r, Wired = IsWired(g, r), Expired = now - r.At > KeepAsleep });
                }
                foreach (var x in items)
                {
                    // 被合并的入口也要标记为已处理，否则会被“自动发现”当成另一台没有电量的设备；
                    // 充电往往超过保留时间，因此过期的读数仍参与合并判断，只是不再显示
                    bool replaced = items.Exists(y => !y.Expired && Replaces(y, x));
                    if (x.Expired && !replaced) continue;
                    if (IsDistinct(x.Group.First.Container)) handled.Add(x.Group.First.Container);
                    if (!replaced) output.Add(ToDevice(x.Group, x.Reading, x.Wired));
                }
                // 程序启动时鼠标已插着线，它的接收器就从未有过读数，同样视为已由数据线那一份代表。
                // 每根数据线最多对应一个接收器：已经合并过的不再认领，以免隐藏另一只休眠中的同系列鼠标
                var claimed = new HashSet<VendorGroup>();
                foreach (var y in items)
                {
                    if (!y.Wired || !y.Reading.Fresh || items.Exists(x => Replaces(y, x))) continue;
                    var idle = work.Find(g => IsIdle(g, y, false) && !claimed.Contains(g)) ?? work.Find(g => IsIdle(g, y, true) && !claimed.Contains(g));
                    if (idle == null) continue;
                    claimed.Add(idle);
                    handled.Add(idle.First.Container);
                }
            }
        }

        /// <summary>g 是没有任何读数的接收器，且与数据线 y 型号相同（byFamily 时为同一家族）。</summary>
        static bool IsIdle(VendorGroup g, Item y, bool byFamily)
        {
            State s;
            if (g == y.Group || !states.TryGetValue(g.Key, out s) || s.Last.Count > 0 || !IsDistinct(g.First.Container)) return false;
            return byFamily ? s.Family != null && s.Family == y.Reading.Family : s.Model != null && s.Model == ModelOf(y.Reading);
        }

        sealed class Item { public VendorGroup Group; public State State; public Reading Reading; public bool Wired, Expired; }

        /// <summary>
        /// 接线充电时，同一只鼠标会在数据线与接收器上各出现一次。返回 true 表示 y 与 x 是同一台设备，且应显示 y。
        /// </summary>
        static bool Replaces(Item y, Item x)
        {
            if (y.Group == x.Group) return false;
            string model = ModelOf(x.Reading);
            if (model != null && model == ModelOf(y.Reading) && y.Wired != x.Wired)
                return y.Reading.Fresh != x.Reading.Fresh ? y.Reading.Fresh : y.Wired;      // 都有应答时以数据线为准
            // 型号不明：x 自 y 插入后再也没有应答，说明设备换到了 y 上
            return x.Reading.Family != null && x.Reading.Family == y.Reading.Family
                && y.Reading.Fresh && !x.Reading.Fresh && y.State.SeenAt > x.Reading.At.AddSeconds(1);
        }

        /// <summary>“无线鼠标”之类的泛称由多种设备共用，不能据此认定是同一台设备。</summary>
        static string ModelOf(Reading r)
        {
            if (r.Model != null) return r.Model;
            if (string.IsNullOrEmpty(r.Name) || r.Name.Contains("无线")) return null;
            foreach (var s in new[] { "鼠标", "键盘", "耳机", "手柄" }) if (r.Name.EndsWith(s)) return null;
            return r.Name;
        }

        /// <summary>空容器和“本机”容器会被互不相关的设备共用，不能据此判断是同一台设备。</summary>
        static bool IsDistinct(Guid c) { return c != Guid.Empty && c != Discovery.LocalMachine; }

        static void Poll(VendorGroup g, List<VendorDriver> ds)
        {
            State s;
            int min = 0;
            lock (sync)
            {
                var now = Clock();
                if (!states.TryGetValue(g.Key, out s))
                {
                    states[g.Key] = s = new State { SeenAt = now, Gentle = ds.Exists(d => d.Gentle) };
                    g.JustSeen = running;
                    if (s.Gentle && running) s.NotBefore = now.AddSeconds(GentleSettleSec);
                }
                if (now < s.NotBefore) return;
                foreach (var d in ds) min = Math.Max(min, d.MinIntervalSec);
                s.NotBefore = now.AddSeconds(min);
            }
            foreach (var d in ds)
            {
                bool done = false;
                foreach (var h in g.Hids)
                {
                    if (!d.Match(h, g)) continue;
                    try { done = d.Query(h, g); } catch { }
                    if (done) break;
                }
                if (done) break;
            }
            lock (sync)
            {
                var now = Clock();
                foreach (var r in s.Last) r.Fresh = false;
                foreach (var r in g.Readings)
                {
                    r.At = now;
                    r.Fresh = true;
                    if (r.Level >= 0) continue;
                    var old = s.Last.Find(x => x.Sub == r.Sub);
                    if (old != null) r.Level = old.Level;
                }
                s.Model = g.Model ?? s.Model;
                s.Family = g.Family ?? s.Family;
                if (g.Readings.Count > 0)
                {
                    // 同一接收器上没有应答的其他设备可能只是休眠，保留它们的上一次读数
                    var merged = new List<Reading>(g.Readings);
                    foreach (var old in s.Last) if (!g.Readings.Exists(r => r.Sub == old.Sub)) merged.Add(old);
                    s.Last = merged;
                }
                else if (g.Offline) s.Last = new List<Reading>();

                if (s.Gentle)
                {
                    if (g.Readings.Count > 0 || g.Offline) s.Failures = 0;
                    else s.NotBefore = now.AddSeconds(Math.Min(GentleBackoffMaxSec, GentleBackoffSec << Math.Min(s.Failures++, 4)));
                }
                if (g.RetryMs > 0) s.NotBefore = now.AddMilliseconds(g.RetryMs);
            }
            if (g.RetryMs > 0) ScheduleRetry(g.RetryMs);
        }

        static Timer retry;      // 保留引用，避免计时器在触发前被回收

        static void ScheduleRetry(int ms)
        {
            var t = new Timer(delegate { var h = RetryDue; if (h != null) h(); }, null, ms, Timeout.Infinite);
            lock (sync) { if (retry != null) retry.Dispose(); retry = t; }
        }

        static bool IsWired(VendorGroup g, Reading r)
        {
            return r.Wired ?? (g.Product.Length > 0 && !Discovery.LooksWireless(g.Product));
        }

        static DeviceBattery ToDevice(VendorGroup g, Reading r, bool wired)
        {
            // 单台设备的 ID 以容器结尾，换了识别方式后仍能按容器找回别名；接收器带多台设备时再加后缀区分
            var d = new DeviceBattery();
            d.Id = string.Format("vd:{0:X4}{1:X4}:{2}", g.Vid, g.Pid, g.First.Container) + (r.Sub.Length > 0 ? "|" + r.Sub : "");
            d.Container = IsDistinct(g.First.Container) ? g.First.Container : Guid.Empty;
            d.Kind = r.Kind ?? Hid.KindFromCollections(g.Hids, g.First.Container, g.Product);
            d.Name = r.Name ?? CleanName(g.Product);
            if (Discovery.IsGeneric(d.Name)) d.Name = Discovery.DefaultName(d.Kind, "2.4G 接收器");
            d.Level = r.Level;
            d.Charging = r.Charging;
            d.StaleLevel = r.Stale;
            d.Connection = wired ? "USB" : "2.4G 接收器";
            return d;
        }

        public static string CleanName(string name)
        {
            foreach (var s in new[] { " USB Receiver", " Wireless Receiver", " Receiver", " USB Dongle", " Dongle", " 2.4G" })
                if (name != null && name.Length > s.Length && name.EndsWith(s, StringComparison.OrdinalIgnoreCase))
                    name = name.Substring(0, name.Length - s.Length).Trim();
            return name;
        }

        // ───────── 各协议共用的小工具 ─────────

        public static bool In(ushort v, params ushort[] list) { return Array.IndexOf(list, v) >= 0; }

        /// <summary>报告是否以给定字节开头（-1 表示该字节任意）。</summary>
        public static bool Starts(byte[] r, int minLength, params int[] prefix)
        {
            if (r.Length < minLength || r.Length < prefix.Length) return false;
            for (int i = 0; i < prefix.Length; i++) if (prefix[i] >= 0 && r[i] != prefix[i]) return false;
            return true;
        }

        public static byte Sum(byte[] b, int from, int to)
        {
            int s = 0;
            for (int i = from; i < to; i++) s += b[i];
            return (byte)s;
        }

        /// <summary>按“电压→百分比”曲线线性插值；points 为按电压从高到低排列的 {毫伏, 百分比}。</summary>
        public static int FromVoltage(int mv, int[,] points)
        {
            int n = points.GetLength(0);
            if (mv >= points[0, 0]) return points[0, 1];
            for (int i = 1; i < n; i++)
                if (mv >= points[i, 0])
                    return points[i, 1] + (points[i - 1, 1] - points[i, 1]) * (mv - points[i, 0]) / (points[i - 1, 0] - points[i, 0]);
            return points[n - 1, 1];
        }
    }
}
