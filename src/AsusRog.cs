using System;
using System.Collections.Generic;

namespace BatteryLevel
{
    /// <summary>
    /// 华硕 ROG / TUF：无线键盘、鼠标（专用接收器、Omni 接收器或数据线）与部分无线耳机。
    /// 查询指令为 [报告ID] 12 01（键盘）/ 12 07（鼠标）。协议参考 G-Helper 与 Wireless-Device-Battery-Monitor。
    /// </summary>
    static class AsusRog
    {
        const ushort Vid = 0x0B05, OmniPid = 0x1ACE;

        sealed class Model
        {
            public string Name; public DeviceKind Kind;
            public bool Direct = true;     // 可通过自己的接收器/数据线读取（无编号报告）
            public bool Omni;              // 可通过 Omni 接收器的编号报告读取
            public int Interface, Offset, Scale = 1;
        }

        static readonly Dictionary<ushort, Model> models = CreateModels();

        static Dictionary<ushort, Model> CreateModels()
        {
            var t = new Dictionary<ushort, Model>();
            // 键盘：接口 1，电量在 [6]（Falchion 在 [11]）
            Kb(t, "Azoth", 6, 0x1A83); Kb(t, "Azoth 96 HE", 6, 0x1C10); Kb(t, "Azoth Extreme", 6, 0x1B3F);
            Kb(t, "Azoth Extreme SE", 6, 0x1CEF); Kb(t, "Azoth X", 6, 0x1C25, 0x1C24); Kb(t, "Falchion", 11, 0x193E, 0x193C);
            Kb(t, "Falchion RX", 11, 0x1B04); Kb(t, "Strix Scope II 96", 6, 0x1AAE); Kb(t, "Strix Scope II 96 RX", 6, 0x1B78);
            Kb(t, "Strix Scope RX TKL", 6, 0x1A07); Kb(t, "Azoth", 6, 0x1A85);
            t[0x1B04].Interface = t[0x1A07].Interface = -1;
            t[0x1A85].Omni = true;
            OmniKb(t, "Azoth Extreme", 6, 0x1B42); OmniKb(t, "Azoth Extreme SE", 6, 0x1CF1); OmniKb(t, "Falchion RX Low Profile", 11, 0x1B06);
            OmniKb(t, "Strix Scope II 96", 6, 0x1AB0); OmniKb(t, "Strix Scope II 96 RX", 6, 0x1B7A);

            // 鼠标：接口 0，电量在 [5]；较早的型号只报 0-4 档，每档 25%
            Ms(t, "Chakram", 25, 0x18E5, 0x18E3); Ms(t, "Chakram X", 1, 0x1A1A, 0x1A18); Ms(t, "Gladius II Wireless", 25, 0x18A0);
            Ms(t, "Gladius III Wireless", 1, 0x197F, 0x197D); Ms(t, "Gladius III Aimpoint", 1, 0x1A72, 0x1A70);
            Ms(t, "Gladius III Aimpoint EVA-02", 1, 0x1B0C, 0x1B0A); Ms(t, "Harpe Ace Aim Lab", 1, 0x1A94, 0x1A92);
            Ms(t, "Harpe Ace Extreme", 1, 0x1B67); Ms(t, "Harpe Ace Mini", 1, 0x1B63); Ms(t, "Harpe II Ace", 1, 0x1C69);
            Ms(t, "Keris Wireless", 25, 0x1960, 0x195E, 0x1A59, 0x1A57); Ms(t, "Keris Wireless Aimpoint", 1, 0x1A68, 0x1A66);
            Ms(t, "Keris II Ace", 1, 0x1B16); Ms(t, "Keris II Origin", 1, 0x1C0C); Ms(t, "Keris II Origin KJP", 1, 0x1D4C);
            Ms(t, "Pugio II", 25, 0x1908, 0x1906); Ms(t, "Spatha X", 1, 0x1979, 0x1977); Ms(t, "Strix Carry", 25, 0x18B4);
            Ms(t, "Strix Impact II Wireless", 25, 0x1949, 0x1947);
            Ms(t, "TUF M4 Wireless", 1, 0x19F4); Ms(t, "TX Gaming Mouse", 1, 0x1A8D); Ms(t, "TX Gaming Mouse Mini", 1, 0x1AF5, 0x1AF3);
            Ms(t, "TUF Gaming Mini Miku", 1, 0x1C57, 0x1C56);
            t[0x18A0].Interface = 2;
            t[0x18B4].Interface = 1; t[0x18B4].Offset = 7;
            t[0x1A72].Omni = t[0x1A94].Omni = t[0x1A68].Omni = true;
            OmniMs(t, "Harpe Ace Extreme", 0x1B68, 0x1B69); OmniMs(t, "Harpe Ace Mini", 0x1B65); OmniMs(t, "Harpe II Ace", 0x1AD0);
            OmniMs(t, "Keris Wireless Aimpoint", 0x1A6A); OmniMs(t, "Keris II Ace", 0x1B1A, 0x1B18); OmniMs(t, "Keris II Origin", 0x1C0E);
            OmniMs(t, "Keris II Origin KJP", 0x1D4E); OmniMs(t, "Strix Impact III Wireless", 0x1AD7);
            return t;
        }

        static void Kb(Dictionary<ushort, Model> t, string name, int offset, params ushort[] pids)
        {
            foreach (var p in pids) t[p] = new Model { Name = "ROG " + name, Kind = DeviceKind.Keyboard, Interface = 1, Offset = offset };
        }
        static void OmniKb(Dictionary<ushort, Model> t, string name, int offset, params ushort[] pids)
        {
            Kb(t, name, offset, pids);
            foreach (var p in pids) { t[p].Omni = true; t[p].Direct = false; }
        }
        static void Ms(Dictionary<ushort, Model> t, string name, int scale, params ushort[] pids)
        {
            foreach (var p in pids)
                t[p] = new Model { Name = name.StartsWith("T") ? name : "ROG " + name, Kind = DeviceKind.Mouse, Interface = 0, Offset = 5, Scale = scale };
        }
        static void OmniMs(Dictionary<ushort, Model> t, string name, params ushort[] pids)
        {
            Ms(t, name, 1, pids);
            foreach (var p in pids) { t[p].Omni = true; t[p].Direct = false; }
        }

        public static void Register(List<VendorDriver> list)
        {
            list.Add(new VendorDriver("ROG Omni 接收器", (h, g) => IsOmni(h) && h.Collection == 1, ReadOmni));
            list.Add(new VendorDriver("ROG 键鼠", IsDirect, ReadDirect));
            list.Add(new VendorDriver("ROG 键鼠（编号报告）", IsNumbered, ReadNumbered));
            list.Add(new VendorDriver("ROG 耳机", IsHeadset, ReadHeadset));
        }

        enum Reply { None, Asleep, Ok }

        static Reply Ask(HidPort p, byte rid, byte cmd, byte sub, out byte[] r)
        {
            r = p.Ask(500, x => x.Length >= 12 && x[0] == rid && ((x[1] == 0xFF && x[2] == 0xAA) || (x[1] == cmd && x[2] == sub)), rid, cmd, sub);
            return r == null ? Reply.None : r[1] == 0xFF ? Reply.Asleep : Reply.Ok;
        }

        static bool ReadModel(HidPort p, byte rid, Model m, VendorGroup g, string sub)
        {
            byte[] r;
            bool kb = m.Kind == DeviceKind.Keyboard;
            var reply = Ask(p, rid, 0x12, (byte)(kb ? 0x01 : 0x07), out r);
            if (reply == Reply.None) return false;
            if (reply == Reply.Asleep) return true;
            int level = r[m.Offset] * m.Scale;
            if (level > 100) return true;
            var d = g.Add(level, kb ? r[9] == 1 : r[10] != 0);
            d.Name = m.Name;
            d.Kind = m.Kind;
            d.Sub = sub;
            if (rid != 0) d.Wired = false;
            return true;
        }

        static bool IsDirect(HidInfo h, VendorGroup g)
        {
            Model m;
            return h.Vid == Vid && h.UsagePage >= 0xFF00 && h.OutLen >= 12 && models.TryGetValue(h.Pid, out m) && m.Direct
                && (m.Interface < 0 || h.Interface == m.Interface);
        }

        static bool ReadDirect(HidInfo h, VendorGroup g)
        {
            g.Model = models[h.Pid].Name;
            using (var p = HidPort.Open(h)) return ReadModel(p, 0, models[h.Pid], g, "");
        }

        // 型号自己的接收器也可能使用与 Omni 相同的编号报告：键盘在 col02（ID 2），鼠标在 col03（ID 3）
        static bool IsNumbered(HidInfo h, VendorGroup g)
        {
            Model m;
            return h.Vid == Vid && h.Interface == 2 && h.OutLen >= 12 && models.TryGetValue(h.Pid, out m) && m.Omni
                && h.Collection == Column(m);
        }

        static int Column(Model m) { return m.Kind == DeviceKind.Keyboard ? 2 : 3; }

        static bool ReadNumbered(HidInfo h, VendorGroup g)
        {
            var m = models[h.Pid];
            g.Model = m.Name;
            using (var p = HidPort.Open(h)) return ReadModel(p, (byte)Column(m), m, g, "");
        }

        static bool IsOmni(HidInfo h) { return h.Vid == Vid && h.Pid == OmniPid && h.Interface == 2 && h.OutLen >= 12; }

        static bool ReadOmni(HidInfo h, VendorGroup g)
        {
            byte[] r;
            using (var p = HidPort.Open(h))
                if (Ask(p, 0x01, 0xA0, 0x00, out r) != Reply.Ok) return false;
            // 从 [5] 起每 4 字节一个已配对设备，前两字节为产品 ID
            for (int at = 5; at + 1 < r.Length; at += 4)
            {
                ushort pid = (ushort)(r[at] | r[at + 1] << 8);
                if (pid == 0) break;
                Model m;
                if (!models.TryGetValue(pid, out m) || !m.Omni) continue;
                foreach (var c in g.Hids)
                {
                    if (!IsOmni(c) || c.Collection != Column(m)) continue;
                    using (var p = HidPort.Open(c))
                        if (ReadModel(p, (byte)Column(m), m, g, pid.ToString("X4"))) break;
                }
            }
            return true;
        }

        // ───────── 耳机 ─────────

        static bool IsHeadset(HidInfo h, VendorGroup g)
        {
            return h.Vid == Vid && Vendors.In(h.Pid, 0x1B82, 0x1B84, 0x1AFA, 0x1E6B) && h.Interface == 3 && h.Is(0xFF00, 0x0001)
                && h.InLen >= 8 && h.OutLen >= 8;
        }

        static bool ReadHeadset(HidInfo h, VendorGroup g)
        {
            using (var p = HidPort.Open(h))
            {
                Func<byte, byte[]> ask = c => p.Ask(1200, x => x.Length >= 8 && x[0] == 0xCC
                    && ((x[1] == 0xFF && x[2] == 0xAA) || (x[1] == 0x12 && x[2] == c)), 0xCC, 0x12, c);
                var r = ask(0x07);
                if (r == null) return false;
                if (r[1] == 0xFF || (r[5] == 0xFF && r[6] == 0xAA) || r[6] > 100) return true;   // 休眠或关机
                var c1 = ask(0x08);
                var d = g.Add(r[6], c1 != null && c1[1] == 0x12 && c1[5] == 1);
                d.Name = Vendors.In(h.Pid, 0x1B82, 0x1B84) ? "ROG Pelta" : "ROG Delta II";
                d.Kind = DeviceKind.Headset;
                d.Wired = h.Pid == 0x1B82;
                return true;
            }
        }
    }
}
