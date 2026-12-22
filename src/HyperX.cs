using System;
using System.Collections.Generic;
using System.Threading;

namespace BatteryLevel
{
    /// <summary>
    /// HyperX（惠普 03F0 / 金士顿 0951）：Cloud 系列无线耳机、Pulsefire 系列无线鼠标。
    /// 协议参考 HeadsetControl、HyperX-Cloud-II-Wireless 与 Wireless-Device-Battery-Monitor。
    /// </summary>
    static class HyperX
    {
        delegate bool Reader(HidPort p, VendorGroup g);

        sealed class Model
        {
            public string Name; public DeviceKind Kind; public Func<HidInfo, bool> Accept; public Reader Read;
        }

        static readonly Dictionary<uint, Model> models = new Dictionary<uint, Model>();

        static void Add(ushort vid, string name, DeviceKind kind, Func<HidInfo, bool> accept, Reader read, params ushort[] pids)
        {
            foreach (var pid in pids)
                models[(uint)vid << 16 | pid] = new Model { Name = "HyperX " + name, Kind = kind, Accept = accept, Read = read };
        }

        static HyperX()
        {
            const DeviceKind HS = DeviceKind.Headset, MS = DeviceKind.Mouse;
            Func<HidInfo, bool> vendor62 = h => h.UsagePage >= 0xFF00 && h.OutLen >= 62 && h.InLen >= 62;
            Func<HidInfo, bool> ff90 = h => h.Is(0xFF90, 0x0303);
            Func<HidInfo, bool> flight = h => h.UsagePage >= 0xFF00 && h.OutLen >= 3;

            Add(0x03F0, "Cloud III Wireless", HS, h => h.OutLen == 62 && h.InLen == 62, Cloud3, 0x0FCC, 0x05B7, 0x0C9D);
            Add(0x03F0, "Cloud II Core Wireless", HS, vendor62, Cloud3, 0x069F, 0x0995, 0x0795);
            Add(0x03F0, "Cloud III S Wireless", HS, h => h.OutLen == 64 && h.InLen == 64, Cloud3S, 0x06BE, 0x02CC);
            Add(0x03F0, "Cloud Stinger 3 Wireless", HS, h => h.OutLen == 64 && h.InLen == 64, Cloud3S, 0x03C6);
            Add(0x03F0, "Cloud II Wireless", HS, ff90, Cloud2, 0x0696, 0x018B, 0x0C8C);
            Add(0x03F0, "Cloud Stinger 2 Wireless", HS, ff90, Cloud2, 0x0D93);
            Add(0x0951, "Cloud II Wireless", HS, h => h.OutLen == 62, Kingston, 0x1718);
            Add(0x0951, "Cloud Flight S", HS, h => h.Is(0xFF13, 0x0001) && h.OutLen == 62, Kingston, 0x16EA, 0x16EB);
            Add(0x03F0, "Cloud Alpha Wireless", HS, flight, CloudAlpha, 0x098D);
            Add(0x03F0, "Cloud Alpha 2 Wireless", HS, h => h.Is(0xFF13, 0xFF00), Alpha2, 0x08BE);
            Add(0x0951, "Cloud Flight", HS, flight, CloudFlight, 0x16C4, 0x1723, 0x1749);
            Add(0x03F0, "Cloud Flight", HS, flight, CloudFlight, 0x0E90);

            Func<HidInfo, bool> haste2 = h => h.UsagePage >= 0xFF00 && h.OutLen >= 2 && h.InLen >= 8;
            Add(0x03F0, "Pulsefire Haste 2 Wireless", MS, haste2, Alpha2, 0x0F98, 0x0D97);
            Add(0x03F0, "Pulsefire Haste 2 Core Wireless", MS, haste2, Alpha2, 0x0AB5);
            Add(0x03F0, "Pulsefire Haste 2 Mini", MS, haste2, Alpha2, 0x0DA0);
            Add(0x03F0, "Pulsefire Saga Pro", MS, haste2, Alpha2, 0x06BF);
            Add(0x03F0, "Pulsefire Haste Wireless", MS, h => h.Is(0xFF00, 0x0001) && h.InLen >= 65 && h.OutLen >= 65, Haste, 0x028E, 0x048E);
            Add(0x0951, "Pulsefire Dart", MS, h => h.UsagePage == 0xFF00 && h.OutLen >= 2 && h.InLen >= 7, Dart, 0x16E1);
        }

        static Model Find(HidInfo h)
        {
            Model m;
            return models.TryGetValue((uint)h.Vid << 16 | h.Pid, out m) && m.Accept(h) ? m : null;
        }

        public static void Register(List<VendorDriver> list)
        {
            // 查询过于频繁会影响部分型号的音频，因此每分钟最多查询一次。
            // Stinger 2 的接收器在配对时被查询会断开连接，要重新插拔才能恢复，须更加克制
            list.Add(new VendorDriver("HyperX Stinger 2", (h, g) => h.Pid == 0x0D93 && Find(h) != null, Read) { MinIntervalSec = 60, Gentle = true });
            list.Add(new VendorDriver("HyperX", (h, g) => h.Pid != 0x0D93 && Find(h) != null, Read) { MinIntervalSec = 55 });
        }

        static bool Read(HidInfo h, VendorGroup g)
        {
            var m = Find(h);
            g.Model = m.Name;
            using (var p = HidPort.Open(h))
            {
                if (!m.Read(p, g)) return false;
                foreach (var r in g.Readings)
                {
                    r.Name = m.Name;
                    r.Kind = m.Kind;
                    r.Wired = h.Pid == 0x0D97 || h.Pid == 0x048E;
                }
                return true;
            }
        }

        static bool Off(VendorGroup g) { g.Offline = true; return true; }

        static bool Cloud3(HidPort p, VendorGroup g)
        {
            Func<byte, byte[]> ask = c => p.Ask(800, x => Vendors.Starts(x, 5, 0x66, c), 0x66, c);
            var r = ask(0x82);
            if (r == null) return false;
            if (r[2] == 0) return Off(g);
            var c1 = ask(0x8A);
            r = ask(0x89);
            if (r != null && r[4] <= 100) g.Add(r[4], c1 != null && c1[2] == 1);
            return true;
        }

        static bool Cloud3S(HidPort p, VendorGroup g)
        {
            Func<byte, byte[]> ask = c => p.Ask(1000, x => Vendors.Starts(x, 7, 0x0C, -1, -1, -1, -1, c) && x[6] != 0xFF,
                0x0C, 0x02, 0x03, 0x01, 0x00, c);
            var r = ask(0x02);
            if (r == null) return false;
            if (r[6] != 2) return Off(g);
            r = ask(0x06);
            var c1 = ask(0x48);
            if (r != null && r[6] <= 100) g.Add(r[6], c1 != null && (c1[6] == 1 || c1[6] == 2));
            return true;
        }

        static bool Cloud2(HidPort p, VendorGroup g)
        {
            Func<byte, byte[]> ask = c => p.Ask(1000, x => Vendors.Starts(x, 8, 0x06, 0xFF, 0xBB, c), 0x06, 0xFF, 0xBB, c);
            byte[] r;
            if (g.Pid == 0x0D93)     // Stinger 2 须先确认耳机在线
            {
                if ((r = ask(0x01)) == null) return false;
                if (r[4] != 1) return Off(g);
            }
            if ((r = ask(0x02)) == null) return false;
            var c1 = r[7] >= 1 && r[7] <= 100 ? ask(0x03) : null;
            if (r[7] <= 100) g.Add(r[7], c1 != null && (c1[4] == 1 || (g.Pid == 0x0D93 && c1[4] == 2)));
            return true;
        }

        static bool Kingston(HidPort p, VendorGroup g)
        {
            bool cloud2 = g.Pid == 0x1718;
            Func<byte, byte[]> ask = delegate (byte c)
            {
                if (cloud2) p.GetInput(0x06);     // 须在写入所用的句柄上先读取一次，否则该接收器会丢弃写入；每个句柄也只接受一次写入
                return p.Ask(1000, x => Vendors.Starts(x, 8, 0x0B, -1, 0xBB, c),
                    0x06, 0x00, 0x02, 0x00, 0x9A, 0x00, 0x00, 0x68, 0x4A, 0x8E, 0x0A, 0x00, 0x00, 0x00, 0xBB, c, 0x00);
            };
            var r = ask(0x02);
            if (r == null) return false;
            var c1 = cloud2 ? null : ask(0x03);
            if (r[7] <= 100) g.Add(r[7], c1 != null && c1[4] == 1);
            return true;
        }

        static bool CloudAlpha(HidPort p, VendorGroup g)
        {
            Func<byte, byte[]> ask = c => p.Ask(1000, x => Vendors.Starts(x, 4, 0x21, -1, c), 0x21, 0xBB, c);
            var r = ask(0x03);
            if (r == null) return false;
            if (r[3] == 1) return Off(g);
            var c1 = ask(0x0C);
            r = ask(0x0B);
            if (r != null && r[3] <= 100) g.Add(r[3], c1 != null && c1[3] == 1);
            return true;
        }

        // Pulsefire Haste 2 系列开机后的几秒内固定上报 40%，之后才是真实电量。
        // 记录每只鼠标连上接收器的时间（MaxValue 表示未连接），这段时间内的 40% 不采信
        const int HasteFakeLevel = 40, HasteSettleMs = 6000;
        static readonly Dictionary<string, DateTime> linkUp = new Dictionary<string, DateTime>();

        static bool IsSettled(VendorGroup g, bool linked)
        {
            lock (linkUp)
            {
                DateTime at;
                var now = Vendors.Clock();
                bool known = linkUp.TryGetValue(g.Key, out at);
                if (!linked) at = DateTime.MaxValue;
                else if (g.JustSeen || at == DateTime.MaxValue) at = now;
                else if (!known) at = DateTime.MinValue;      // 程序启动时已经连着，视为早已开机
                linkUp[g.Key] = at;
                return linked && (now - at).TotalMilliseconds >= HasteSettleMs;
            }
        }

        /// <summary>Cloud Alpha 2 与 Pulsefire Haste 2 系列。</summary>
        static bool Alpha2(HidPort p, VendorGroup g)
        {
            var link = p.Ask(1000, x => Vendors.Starts(x, 8, 0x53, 0x01), 0x52, 0x01);
            bool cable = g.Pid == 0x0D97, linked = cable || link == null || link[2] != 0;
            bool settled = g.Pid == 0x08BE || cable || IsSettled(g, linked);
            if (!linked) return Off(g);
            for (int i = 0; i < 4; i++)
            {
                var r = p.Ask(800, x => Vendors.Starts(x, 8, 0x51, 0x02) || (x.Length > 0 && x[0] == 0xFF), 0x50, 0x02);
                if (r == null) return link != null;
                if (r[0] == 0xFF) { Thread.Sleep(30); continue; }     // 鼠标正在唤醒，稍后重试
                if (r[2] == HasteFakeLevel && !settled) { g.RetryMs = HasteSettleMs + 1000; return true; }
                if (r[2] <= 100) g.Add(r[2], r[3] == 1 || (r[3] == 2 && g.Pid != 0x08BE));
                return true;
            }
            return true;
        }

        static bool Haste(HidPort p, VendorGroup g)
        {
            var r = p.Ask(800, x => Vendors.Starts(x, 7, 0, 0x51), 0x00, 0x51);
            if (r == null) return false;
            if (r[5] <= 100) g.Add(r[5], r[6] == 1 || r[6] == 2);
            return true;
        }

        static bool Dart(HidPort p, VendorGroup g)
        {
            var r = p.Ask(1000, x => Vendors.Starts(x, 7, 0, 0x51), 0x00, 0x51);
            if (r == null) return false;
            if (r[2] == 0 && r[3] == 0 && r[4] == 3 && r[5] <= 100) g.Add(r[5], r[6] == 1);
            return true;
        }

        static bool CloudFlight(HidPort p, VendorGroup g)
        {
            // 应答只有电压（毫伏）：[3..4] 高位在前
            Func<byte[], int> volts = x => x[3] << 8 | x[4];
            var r = p.Ask(1000, x => x.Length >= 5 && volts(x) >= 3300 && volts(x) <= 5200, 0x21, 0xFF, 0x05);
            if (r == null) return false;
            if (volts(r) > 0x100B) { g.AddCharging(); return true; }     // 充电时电压被抬高，换算不出真实电量
            g.Add(Math.Max(1, Vendors.FromVoltage(volts(r), FlightCurve)), false);
            return true;
        }

        // HeadsetControl 所用拟合曲线的取样点
        static readonly int[,] FlightCurve =
        {
            { 3975, 100 }, { 3950, 93 }, { 3925, 87 }, { 3900, 82 }, { 3875, 77 }, { 3850, 71 }, { 3825, 64 }, { 3800, 55 },
            { 3775, 46 }, { 3750, 36 }, { 3725, 26 }, { 3700, 16 }, { 3675, 9 }, { 3649, 5 }, { 3500, 0 }
        };
    }
}
