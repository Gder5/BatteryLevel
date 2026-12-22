using System;
using System.Collections.Generic;
using System.Text;

namespace BatteryLevel
{
    /// <summary>
    /// 其他无线耳机：捷波朗（GNP 协议）、罗技新一代游戏耳机（Centurion 协议，不走 HID++）。
    /// 协议参考 jabridge、HeadsetControl 与 Wireless-Device-Battery-Monitor。
    /// </summary>
    static class Headsets
    {
        public static void Register(List<VendorDriver> list)
        {
            list.Add(new VendorDriver("捷波朗", IsJabra, ReadJabra));
            list.Add(new VendorDriver("罗技 Centurion 耳机", IsCenturion, ReadCenturion));
        }

        // ───────── 捷波朗 ─────────

        // DECT 底座与适配器：在同一地址应答的是底座而不是耳机，不查询
        static readonly HashSet<ushort> dect = new HashSet<ushort>
        {
            0x1000, 0x1016, 0x1017, 0x1018, 0x1021, 0x1022, 0x1023, 0x1037, 0x1038, 0x1039, 0x1041, 0x1042,
            0x1043, 0x1110, 0x1112, 0x1113, 0x1118, 0x111A, 0x111B, 0x111D, 0x111E, 0x111F, 0x1120, 0x1121,
            0x1122, 0x1123, 0x1124, 0x1126, 0x1131, 0x1132, 0x1133, 0x1134, 0x1135, 0x1136, 0x1140, 0x1141,
            0x1142, 0x1146, 0x1147, 0x1148, 0x114A, 0x114B, 0x114C, 0x114D, 0x114E, 0x114F, 0x1150, 0x1151,
            0xA700, 0xA701, 0xA702, 0xA703, 0xA704, 0xA705, 0xA706, 0xAE60, 0xAE62, 0xAE63
        };

        static bool IsJabra(HidInfo h, VendorGroup g)
        {
            if (h.Vid != 0x0B0E || h.UsagePage != 0xFF00 || h.OutLen < 64 || h.InLen < 64 || dect.Contains(h.Pid)) return false;
            return h.Usage == 5 || (h.Usage == 1 && !g.Has(x => x.Is(0xFF00, 5)));
        }

        static byte[] AskJabra(HidPort p, byte address, byte cls, byte op, byte seq)
        {
            // 查询 05 目标 00 序号 40|长度 类别 操作；类别 FE 的应答表示拒绝
            return p.Ask(600, x => x.Length >= 9 && x[0] == 5 && x[1] == 0 && x[2] == address && x[3] == seq
                    && (x[4] & 0xC0) == 0xC0 && (x[5] == 0xFE || (x[5] == cls && x[6] == op)),
                0x05, address, 0x00, seq, 0x46, cls, op);
        }

        static bool ReadJabra(HidInfo h, VendorGroup g)
        {
            bool dongle = g.Product.IndexOf("Link", StringComparison.OrdinalIgnoreCase) >= 0;
            using (var p = HidPort.Open(h))
            {
                foreach (byte address in dongle ? new byte[] { 4 } : new byte[] { 8, 4 })   // 4 = 适配器后的耳机，8 = 直连的耳机
                {
                    var r = AskJabra(p, address, 0x12, 0x02, 0x21);
                    if (r == null) continue;
                    if (r[5] == 0xFE)
                    {
                        if (address == 4) { g.Offline = true; return true; }
                        continue;
                    }
                    if (r[8] > 100) return true;
                    var d = g.Add(r[8], (r[7] & 1) != 0);
                    d.Kind = DeviceKind.Headset;
                    d.Wired = address == 8;
                    var n = AskJabra(p, address, 0x02, 0x00, 0x22);
                    if (n != null && n[5] != 0xFE && n[7] > 0 && 8 + n[7] <= n.Length) d.Name = Encoding.UTF8.GetString(n, 8, n[7]).Trim('\0', ' ');
                    if (string.IsNullOrEmpty(d.Name)) d.Name = dongle ? "Jabra 耳机" : null;
                    return true;
                }
            }
            return false;
        }

        // ───────── 罗技 Centurion ─────────

        static bool IsCenturion(HidInfo h, VendorGroup g)
        {
            return h.Vid == 0x046D && Vendors.In(h.Pid, 0x0AF7, 0x0B18, 0x0B21, 0x0B35) && h.UsagePage == 0xFFA0 && h.OutLen >= 64 && h.InLen >= 64;
        }

        /// <summary>帧：前缀 长度+1 00 载荷。</summary>
        static byte[] Frame(byte[] prefix, params byte[] payload)
        {
            var f = new byte[prefix.Length + 2 + payload.Length];
            prefix.CopyTo(f, 0);
            f[prefix.Length] = (byte)(payload.Length + 1);
            payload.CopyTo(f, prefix.Length + 2);
            return f;
        }

        static byte[] Payload(byte[] prefix, byte[] r)
        {
            int n = prefix.Length;
            if (r.Length < n + 3) return null;
            for (int i = 0; i < n; i++) if (r[i] != prefix[i]) return null;
            int len = r[n];
            if (len <= 1 || len + n >= r.Length) return null;
            var p = new byte[len - 1];
            Array.Copy(r, n + 2, p, 0, p.Length);
            return p;
        }

        /// <summary>经接收器转发给耳机的查询；返回应答数据，offline 表示耳机不在线。</summary>
        static byte[] Bridged(HidPort p, byte[] prefix, byte bridge, byte index, out bool offline, params byte[] args)
        {
            var msg = new byte[7 + args.Length];
            msg[0] = bridge; msg[1] = 0x11; msg[3] = (byte)(3 + args.Length); msg[5] = index; msg[6] = 0x01;
            args.CopyTo(msg, 7);
            byte[] data = null;
            bool off = false, acked = false;
            p.Ask(1000, delegate (byte[] r)
            {
                var x = Payload(prefix, r);
                if (x == null || x.Length < 2) return false;
                if (x.Length >= 4 && x[0] == 0xFF && x[1] == bridge && x[2] == 0x11) return off = true;
                if (x[0] != bridge) return false;
                if (x[1] == 0x00) return off = x.Length >= 4 && x[3] == 0;
                if (x[1] == 0x11) { acked = true; return false; }
                if (x[1] != 0x10 || x.Length < 7 || x[4] != 0) return false;
                if (x[5] == 0xFF && x[6] == index) return off = true;
                if (x[5] != index) return false;
                data = new byte[x.Length - 7];
                Array.Copy(x, 7, data, 0, data.Length);
                return true;
            }, Frame(prefix, msg));
            offline = off || (data == null && acked);
            return data;
        }

        static bool ReadCenturion(HidInfo h, VendorGroup g)
        {
            var prefix = h.Pid == 0x0AF7 ? new byte[] { 0x51 } : new byte[] { 0x50, 0x23 };
            using (var p = HidPort.Open(h))
            {
                // 先问接收器“转发”功能的索引，再经转发问耳机电量功能(0x0104)的索引
                byte bridge = 0;
                p.Ask(1000, delegate (byte[] r)
                {
                    var x = Payload(prefix, r);
                    if (x == null || x.Length < 3 || x[0] != 0) return false;
                    bridge = x[2];
                    return true;
                }, Frame(prefix, 0x00, 0x01, 0x00, 0x03));
                if (bridge == 0) return false;

                bool offline;
                var d = Bridged(p, prefix, bridge, 0x00, out offline, 0x01, 0x04);
                if (d != null && d.Length > 0 && d[0] != 0) d = Bridged(p, prefix, bridge, d[0], out offline);
                else d = null;
                if (offline) { g.Offline = true; return true; }
                if (d == null || d.Length == 0 || d[0] > 100) return true;

                // [0] 电量%，[2] 状态：1/2 充电中，3 已充满
                var b = g.Add(d[0], d.Length > 2 && d[2] >= 1 && d[2] <= 3);
                b.Kind = DeviceKind.Headset;
                b.Wired = false;
                b.Name = h.Pid == 0x0AF7 ? "PRO X 2 LIGHTSPEED" : h.Pid == 0x0B18 ? "G522 LIGHTSPEED" : h.Pid == 0x0B21 ? "G325 LIGHTSPEED" : "ASTRO A20 X";
                return true;
            }
        }
    }
}
