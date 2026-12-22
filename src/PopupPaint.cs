using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace BatteryLevel
{
    /// <summary>电量面板的布局与绘制。每台设备画成一节横放的电池：底色填充到当前电量，右端是电极。</summary>
    sealed partial class PopupForm
    {
        // 逻辑尺寸（96 DPI）
        const int LogicalWidth = 344, Pad = 14, HeaderH = 66, FooterH = 44;
        const int RowH = 58, PlainH = 38, Gap = 6, SectionH = 30, EmptyH = 132;
        const int ChartH = 64, DetailH = 144, PlainDetailH = 84, Terminal = 5;

        const TextFormatFlags Line = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter
            | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        const TextFormatFlags Center = Line | TextFormatFlags.HorizontalCenter;

        string iconFontName;
        Font fTitle, fSub, fName, fPercent, fUnit, fGlyph, fGlyphSmall, fGlyphLarge, fGlyphTiny;

        void CreateFonts()
        {
            iconFontName = FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
            const string ui = "Microsoft YaHei UI";
            fTitle = new Font(ui, 12.5f, FontStyle.Bold);
            fSub = new Font(ui, 8.5f);
            fName = new Font(ui, 10f);
            fPercent = new Font("Segoe UI Semibold", 17f);
            fUnit = new Font("Segoe UI", 9f);
            fGlyph = new Font(iconFontName, 15f);
            fGlyphSmall = new Font(iconFontName, 10.5f);
            fGlyphLarge = new Font(iconFontName, 22f);
            fGlyphTiny = new Font(iconFontName, 8.5f);
        }

        static bool FontExists(string name)
        {
            using (var f = new Font(name, 10f)) return string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase);
        }

        // ───────────────────────────── 布局 ─────────────────────────────

        sealed class Row
        {
            public DeviceBattery D;
            public Rectangle R, Head, Name;      // 整张卡片、始终显示的首行、名称（重命名输入框的位置）
        }

        /// <summary>可以悬停或点击的区域，每次绘制时重新登记，后登记的在上层。</summary>
        sealed class Zone
        {
            public Rectangle R;
            public string Key, Tip;
            public Action Click;
            public bool Live;                    // 鼠标在区域内移动时需要重绘
        }

        readonly List<Row> rows = new List<Row>();
        readonly List<Zone> zones = new List<Zone>();
        Rectangle section;
        int contentH;

        int ViewHeight { get { return Math.Max(0, ClientSize.Height - S(HeaderH) - S(FooterH)); } }

        int MeasureContent() { return LayoutRows(0); }

        void UpdateRows()
        {
            LayoutRows(0);
            scroll = Math.Max(0, Math.Min(scroll, contentH - ViewHeight));
            LayoutRows(S(HeaderH) - scroll);
        }

        /// <summary>
        /// 从 top 开始排列各行，返回内容高度。
        /// 有电量的设备在前；读不到电量的设备排在“未提供电量”分区里，只占一行文字的高度。
        /// </summary>
        int LayoutRows(int top)
        {
            rows.Clear();
            section = Rectangle.Empty;
            int left = S(Pad), width = S(LogicalWidth) - 2 * S(Pad), y = top;
            bool plain = false;
            foreach (var d in devices)
            {
                if (!d.HasBattery && !plain)
                {
                    plain = true;
                    section = new Rectangle(left, y, width, S(SectionH));
                    y += S(SectionH);
                }
                bool open = d.Id == expandedId;
                var r = new Row { D = d };
                int head = S(d.HasBattery ? RowH : PlainH);
                r.R = new Rectangle(left, y, d.HasBattery ? width - S(Terminal) : width, head + (open ? S(d.HasBattery ? DetailH : PlainDetailH) : 0));
                r.Head = new Rectangle(r.R.X, y, r.R.Width, head);
                int tx = r.R.X + S(48);
                r.Name = d.HasBattery ? new Rectangle(tx, y + S(9), r.R.Right - S(82) - tx, S(22))
                    : new Rectangle(tx, y + S(8), S(150), S(22));
                rows.Add(r);
                y += r.R.Height + (d.HasBattery ? S(Gap) : 0);
            }
            contentH = devices.Count == 0 ? S(EmptyH) : y - top;
            return contentH;
        }

        Row RowAt(Point p)
        {
            return InView(p) ? rows.Find(r => r.R.Contains(p)) : null;
        }

        bool InView(Point p) { return p.Y >= S(HeaderH) && p.Y < S(HeaderH) + ViewHeight; }

        Zone ZoneAt(Point p) { return zones.FindLast(z => z.R.Contains(p)); }

        void AddZone(Rectangle r, string key, string tipText, Action click)
        {
            zones.Add(new Zone { R = r, Key = key, Tip = tipText, Click = click });
        }

        // ───────────────────────────── 绘制 ─────────────────────────────

        static void Txt(Graphics g, string s, Font f, Rectangle r, Color c, TextFormatFlags flags) { TextRenderer.DrawText(g, s, f, r, c, flags); }

        static int TextWidth(Graphics g, string s, Font f)
        {
            return TextRenderer.MeasureText(g, s, f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(theme.Background);
            zones.Clear();

            // 先画可滚动的内容，再用标题区和底栏盖住超出的部分（TextRenderer 不受 GDI+ 裁剪影响）
            if (devices.Count == 0) DrawEmpty(g, new Rectangle(S(Pad), S(HeaderH), ClientSize.Width - 2 * S(Pad), S(EmptyH) - S(Gap)));
            else
            {
                if (!section.IsEmpty)
                    Txt(g, "未提供电量", fSub, new Rectangle(section.X + S(4), section.Y + S(4), section.Width, section.Height - S(4)), theme.SubText, Line);
                foreach (var r in rows)
                {
                    if (r.R.Bottom < S(HeaderH) || r.R.Top > S(HeaderH) + ViewHeight) continue;
                    if (r.D.HasBattery) DrawBatteryRow(g, r); else DrawPlainRow(g, r);
                }
                var view = new Rectangle(0, S(HeaderH), ClientSize.Width, ViewHeight);
                foreach (var z in zones) z.R = Rectangle.Intersect(z.R, view);
            }
            DrawHeader(g);
            DrawFooter(g);
            DrawScrollBar(g);
        }

        /// <summary>标题直接说结论：有没有设备需要充电。</summary>
        string Headline()
        {
            if (updated == DateTime.MinValue) return "正在查找设备…";
            int low = 0, known = 0;
            foreach (var d in devices)
            {
                if (d.HasBattery) known++;
                if (d.IsLow) low++;
            }
            if (devices.Count == 0) return "没有发现设备";
            if (known == 0) return "没有读到电量";
            return low == 0 ? "电量都够用" : low + " 台设备该充电了";
        }

        void DrawHeader(Graphics g)
        {
            int W = ClientSize.Width, px = S(Pad) + S(2), bs = S(30);
            using (var b = new SolidBrush(theme.Background)) g.FillRectangle(b, 0, 0, W, S(HeaderH) - 1);

            var refresh = new Rectangle(W - S(Pad) - bs + S(2), S(14), bs, bs);
            var pin = new Rectangle(refresh.X - bs - S(2), refresh.Y, bs, bs);
            int tw = pin.X - px - S(8);

            bool low = devices.Exists(d => d.IsLow);
            Txt(g, Headline(), fTitle, new Rectangle(px - S(1), S(11), tw, S(26)), low ? theme.LowText : theme.Text, Line);
            string sub;
            if (rescanning) sub = "正在重新获取设备…";
            else if (scanning && updated == DateTime.MinValue) sub = "首次扫描需要几秒";
            else sub = devices.Count + " 台设备 · " + updated.ToString("HH:mm") + " 更新";
            Txt(g, sub, fSub, new Rectangle(px, S(37), tw, S(18)), theme.SubText, Line);

            DrawIconButton(g, pin, Settings.Pinned ? "\uE77A" : "\uE718", "pin", 0);
            AddZone(pin, "pin", Settings.Pinned ? "取消固定" : "固定在屏幕上，点别处也不收起", TogglePin);
            DrawIconButton(g, refresh, "\uE72C", "refresh", spin);
            AddZone(refresh, "refresh", "刷新电量 (F5)", delegate { Raise(RefreshRequested); });
        }

        void DrawIconButton(Graphics g, Rectangle r, string glyph, string key, float angle)
        {
            bool on = hoverKey == key || (key == "pin" && Settings.Pinned);
            if (on)
                using (var p = Theme.RoundRect(r, S(7)))
                using (var b = new SolidBrush(theme.Hover)) g.FillPath(b, p);
            Color c = on ? theme.Text : theme.SubText;
            if (angle == 0) { Txt(g, glyph, fGlyphSmall, r, c, Center); return; }
            // TextRenderer 不支持旋转，转动时改用 GDI+ 绘制
            var state = g.Save();
            g.TranslateTransform(r.X + r.Width / 2f, r.Y + r.Height / 2f);
            g.RotateTransform(angle);
            using (var b = new SolidBrush(c))
            using (var f = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(glyph, fGlyphSmall, b, 0, 0, f);
            g.Restore(state);
        }

        void DrawFooter(Graphics g)
        {
            int W = ClientSize.Width, top = ClientSize.Height - S(FooterH);
            using (var b = new SolidBrush(theme.Background)) g.FillRectangle(b, 0, top, W, S(FooterH));
            var bar = new Rectangle(S(Pad), top + S(6), W - 2 * S(Pad), S(30));

            if (removed != null)      // 删除后的提示条，几秒内可以撤销
            {
                using (var p = Theme.RoundRect(bar, S(8)))
                using (var b = new SolidBrush(theme.Hover)) g.FillPath(b, p);
                int uw = TextWidth(g, "撤销", fSub) + S(20);
                var undo = new Rectangle(bar.Right - uw, bar.Y, uw, bar.Height);
                Txt(g, "已删除 “" + removed.Name + "”", fSub, new Rectangle(bar.X + S(10), bar.Y, bar.Width - uw - S(14), bar.Height), theme.Text, Line);
                Txt(g, "撤销", fSub, undo, theme.Accent, Center);
                AddZone(undo, "undo", null, UndoRemove);
                return;
            }

            int w = S(28) + TextWidth(g, "重新获取", fSub) + S(10);
            var rescan = new Rectangle(bar.X - S(6), bar.Y, w, bar.Height);
            DrawTextButton(g, rescan, "\uE721", "重新获取", "rescan", theme.SubText);
            AddZone(rescan, "rescan", "重新查找所有设备，已删除的设备也会恢复显示", delegate { Raise(RescanRequested); });

            var gear = new Rectangle(bar.Right - S(28), bar.Y, S(30), S(30));
            DrawIconButton(g, gear, "\uE713", "settings", 0);
            AddZone(gear, "settings", null, delegate { if (SettingsRequested != null) SettingsRequested(PointToScreen(new Point(gear.Right, gear.Top))); });
        }

        void DrawTextButton(Graphics g, Rectangle r, string glyph, string text, string key, Color c)
        {
            if (hoverKey == key)
            {
                using (var p = Theme.RoundRect(r, S(7)))
                using (var b = new SolidBrush(theme.Hover)) g.FillPath(b, p);
                c = theme.Text;
            }
            Txt(g, glyph, fGlyphTiny, new Rectangle(r.X + S(6), r.Y + S(1), S(18), r.Height), c, Center);
            Txt(g, text, fSub, new Rectangle(r.X + S(28), r.Y, r.Width - S(28), r.Height), c, Line);
        }

        void DrawScrollBar(Graphics g)
        {
            int view = ViewHeight;
            if (contentH <= view || view <= 0) return;
            float h = Math.Max(S(24), view * (float)view / contentH);
            float y = S(HeaderH) + (view - h) * scroll / (contentH - view);
            using (var p = Theme.RoundRect(new RectangleF(ClientSize.Width - S(7), y, S(3), h), S(2)))
            using (var b = new SolidBrush(theme.Terminal)) g.FillPath(b, p);
        }

        // ───────────────────────────── 设备行 ─────────────────────────────

        void DrawBatteryRow(Graphics g, Row row)
        {
            var d = row.D;
            var r = row.R;
            bool open = d.Id == expandedId, hover = hoverKey == "row:" + d.Id;
            Color lc = Theme.LevelColor(d.Level), card = hover ? theme.CardHover : theme.Card;
            var box = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
            var head = new RectangleF(box.X, box.Y, box.Width, row.Head.Height - 1);

            // 电极：充满时点亮
            using (var p = Theme.RoundRect(new RectangleF(r.Right + S(1), row.Head.Y + (row.Head.Height - S(20)) / 2f, S(4), S(20)), S(2)))
            using (var b = new SolidBrush(d.Level >= 100 ? lc : theme.Terminal)) g.FillPath(b, p);

            using (var path = Theme.RoundRect(box, S(10)))
            using (var b = new SolidBrush(card)) g.FillPath(b, path);
            // 电量填充：整行铺淡色，底边加一条深色，既看得清长度又不影响文字。按矩形裁剪同一条圆角路径，圆角处仍是平滑的
            int fill = (int)Math.Round(r.Width * Math.Max(0, Math.Min(100, ShownLevel(d))) / 100f), bar = S(3);
            if (fill > 0)
                using (var path = open ? TopRound(head, S(10)) : Theme.RoundRect(head, S(10)))
                using (var tint = new SolidBrush(Theme.Blend(lc, card, theme.Dark ? 0.24f : 0.13f)))
                using (var solid = new SolidBrush(lc))
                {
                    g.SetClip(new Rectangle(r.X, r.Y, fill, row.Head.Height - bar));
                    g.FillPath(tint, path);
                    g.SetClip(new Rectangle(r.X, row.Head.Bottom - bar, fill, bar));
                    g.FillPath(solid, path);
                    g.ResetClip();
                }
            using (var path = Theme.RoundRect(box, S(10)))
            using (var p = new Pen(d.Id == selectedId ? theme.Accent : theme.CardBorder, d.Id == selectedId ? 2f * scale : 1f)) g.DrawPath(p, path);

            Txt(g, Glyph(d.Kind), fGlyph, new Rectangle(r.X + S(10), row.Head.Y, S(30), row.Head.Height), KindColor(d.Kind), Center);

            // 百分比靠右，字号大小不同，按基线对齐
            int right = r.Right - S(14), uw = TextWidth(g, "%", fUnit), pw = TextWidth(g, d.Level.ToString(), fPercent);
            int ph = TextRenderer.MeasureText(g, "0", fPercent, Size.Empty, TextFormatFlags.NoPadding).Height;
            int py = row.Head.Y + (row.Head.Height - ph) / 2;
            Txt(g, "%", fUnit, new Rectangle(right - uw, py + ph - S(24), uw + S(2), S(20)), theme.SubText, Line);
            Txt(g, d.Level.ToString(), fPercent, new Rectangle(right - uw - S(2) - pw, py, pw + S(2), ph), theme.Text, Line & ~TextFormatFlags.EndEllipsis);
            if (d.Charging)
                Txt(g, "\uE945", fGlyphTiny, new Rectangle(right - uw - S(2) - pw - S(17), row.Head.Y + S(1), S(14), row.Head.Height), theme.GoodText, Center);

            if (d != editing && (editing == null || editing.Id != d.Id)) Txt(g, d.Name, fName, row.Name, theme.Text, Line);
            Txt(g, Subtitle(d), fSub, new Rectangle(row.Name.X, row.Head.Y + S(31), row.Name.Width, S(18)), d.IsLow ? theme.LowText : theme.SubText, Line);

            AddZone(r, "row:" + d.Id, null, delegate { Toggle(d); });
            if (open) DrawDetail(g, row);
        }

        static GraphicsPath TopRound(RectangleF r, float radius)
        {
            float d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
            p.CloseFigure();
            return p;
        }

        void DrawPlainRow(Graphics g, Row row)
        {
            var d = row.D;
            var r = row.R;
            bool open = d.Id == expandedId, sel = d.Id == selectedId;
            if (open || sel || hoverKey == "row:" + d.Id)
                using (var p = Theme.RoundRect(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), S(8)))
                {
                    using (var b = new SolidBrush(open ? theme.Card : theme.Hover)) g.FillPath(b, p);
                    if (sel) using (var pen = new Pen(theme.Accent, 2f * scale)) g.DrawPath(pen, p);
                }
            Txt(g, Glyph(d.Kind), fGlyphSmall, new Rectangle(r.X + S(10), row.Head.Y, S(30), row.Head.Height), KindColor(d.Kind), Center);
            string info = Subtitle(d);
            int right = r.Right - S(14), iw = TextWidth(g, info, fSub);
            var name = new Rectangle(row.Name.X, row.Head.Y, right - iw - S(10) - row.Name.X, row.Head.Height);
            Txt(g, info, fSub, new Rectangle(right - iw, row.Head.Y, iw + S(2), row.Head.Height), theme.SubText, Line);
            if (editing == null || editing.Id != d.Id) Txt(g, d.Name, fName, name, theme.Text, Line);
            AddZone(r, "row:" + d.Id, null, delegate { Toggle(d); });
            if (!open) return;

            string why = d.Charging ? "正在充电，但设备充电时不上报电量，拔线后就会显示。"
                : d.Connection == "USB" ? "这台设备没有上报电量。有线设备没有电池，可以把它从列表里删除。"
                : "这台设备没有上报电量，可能正在休眠，或使用了还不支持的协议。";
            Txt(g, why, fSub, new Rectangle(row.Name.X, row.Head.Bottom, right - row.Name.X, S(38)), theme.SubText,
                TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            DrawActions(g, d, row.Name.X - S(8), row.Head.Bottom + S(44));
        }

        void DrawActions(Graphics g, DeviceBattery d, int x, int y)
        {
            int h = S(28);
            int w = S(28) + TextWidth(g, "重命名", fSub) + S(10);
            var r = new Rectangle(x, y, w, h);
            DrawTextButton(g, r, "\uE70F", "重命名", "rename", theme.SubText);
            AddZone(r, "rename", null, delegate { BeginRename(d); });
            r = new Rectangle(r.Right + S(4), y, S(28) + TextWidth(g, "删除设备", fSub) + S(10), h);
            DrawTextButton(g, r, "\uE74D", "删除设备", "delete", theme.SubText);
            AddZone(r, "delete", null, delegate { Remove(d); });
        }

        // ───────────────────────────── 展开的详情 ─────────────────────────────

        void DrawDetail(Graphics g, Row row)
        {
            var d = row.D;
            int x = row.R.X + S(14), w = row.R.Width - S(28);
            var chart = new Rectangle(x, row.Head.Bottom + S(10), w, S(ChartH));
            DrawChart(g, chart, d);

            History.Summary s;
            summaries.TryGetValue(d.Id, out s);
            var facts = new List<string>();
            if (s != null && s.LastCharge > 0 && !d.Charging) facts.Add("上次充电 " + History.TimeText(s.LastCharge, DateTime.Now));
            if (s != null && s.DropPerHour > 0) facts.Add("每小时约耗 " + s.DropPerHour.ToString(s.DropPerHour < 10 ? "0.0" : "0") + "%");
            if (facts.Count == 0) facts.Add(KindName(d.Kind) + " · " + d.Connection);
            Txt(g, string.Join("  ·  ", facts.ToArray()), fSub, new Rectangle(x, chart.Bottom + S(18), w, S(18)), theme.SubText, Line);
            DrawActions(g, d, x - S(6), chart.Bottom + S(38));
        }

        /// <summary>电量曲线：最多最近 7 天。充电的时段为绿色；离线的时段用细线连接。</summary>
        void DrawChart(Graphics g, Rectangle r, DeviceBattery d)
        {
            long now = History.Unix(DateTime.Now);
            long from = now - 7 * 86400;
            var segs = History.Get(d).FindAll(s => s.End >= from);
            var labels = new Rectangle(r.X, r.Bottom, r.Width, S(16));
            using (var pen = new Pen(theme.CardBorder, 1f)) g.DrawLine(pen, r.X, r.Bottom, r.Right, r.Bottom);
            if (segs.Count == 0 || now - segs[0].Start < 1800)
            {
                Txt(g, "刚开始记录，用一段时间后\n这里会显示电量变化", fSub, new Rectangle(r.X, r.Y + S(12), r.Width, S(40)), theme.SubText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                return;
            }
            from = Math.Max(from, segs[0].Start);
            Func<long, float> X = t => r.X + r.Width * (float)(Math.Max(t, from) - from) / (now - from);
            Func<int, float> Y = v => r.Bottom - (r.Height - S(3)) * v / 100f;

            using (var pen = new Pen(Theme.Blend(Theme.Low, theme.Card, 0.45f), 1f))
            {
                pen.DashPattern = new[] { 3f, 4f };
                g.DrawLine(pen, r.X, Y(Theme.LowThreshold), r.Right, Y(Theme.LowThreshold));
            }
            History.Segment prev = null;
            using (var use = new Pen(theme.Accent, 1.6f * scale))
            using (var charge = new Pen(Theme.Good, 1.6f * scale))
            using (var gap = new Pen(theme.Terminal, 1f))
            using (var useFill = new SolidBrush(Color.FromArgb(theme.Dark ? 46 : 28, theme.Accent)))
            using (var chargeFill = new SolidBrush(Color.FromArgb(theme.Dark ? 46 : 32, Theme.Good)))
                foreach (var s in segs)
                {
                    float x0 = X(s.Start), x1 = X(s.End), y = Y(s.Level);
                    var pen = s.Charging ? charge : use;
                    if (prev != null) g.DrawLine(prev.End == s.Start ? pen : gap, X(prev.End), Y(prev.Level), x0, y);
                    if (x1 > x0)
                    {
                        g.SmoothingMode = SmoothingMode.None;      // 相邻色块之间不能有抗锯齿造成的缝隙
                        g.FillRectangle(s.Charging ? chargeFill : useFill, x0, y, x1 - x0, r.Bottom - y);
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.DrawLine(pen, x0, y, x1, y);
                    }
                    prev = s;
                }

            var zone = new Rectangle(r.X, r.Y, r.Width, r.Height + labels.Height);
            zones.Add(new Zone { R = zone, Key = "chart", Live = true });
            if (hoverKey == "chart" && r.X <= mouse.X && mouse.X <= r.Right)
            {
                // 读出鼠标所指时刻的电量；落在离线时段时取之前最后一次的读数
                long t = from + (long)((now - from) * (double)(mouse.X - r.X) / r.Width);
                var at = segs.FindLast(s => s.Start <= t) ?? segs[0];
                float y = Y(at.Level);
                using (var pen = new Pen(theme.SubText, 1f)) g.DrawLine(pen, mouse.X, r.Y, mouse.X, r.Bottom);
                using (var b = new SolidBrush(at.Charging ? Theme.Good : theme.Accent)) g.FillEllipse(b, mouse.X - S(3), y - S(3), S(6), S(6));
                Txt(g, History.TimeText(t, DateTime.Now) + "   " + at.Level + "%" + (at.Charging ? " 充电中" : at.End < t - 180 ? " 离线" : ""),
                    fSub, labels, theme.Text, Center);
                return;
            }
            Txt(g, History.TimeText(from, DateTime.Now), fSub, labels, theme.SubText, Line);
            Txt(g, "现在", fSub, labels, theme.SubText, Line | TextFormatFlags.Right);
        }

        void DrawEmpty(Graphics g, Rectangle r)
        {
            Txt(g, "\uE702", fGlyphLarge, new Rectangle(r.X, r.Y + S(8), r.Width, S(44)), theme.SubText, Center);
            Txt(g, scanning ? "正在扫描鼠标、键盘、耳机和手柄" : "没有发现外接设备", fName, new Rectangle(r.X, r.Y + S(58), r.Width, S(22)), theme.Text, Center);
            Txt(g, scanning ? "" : "连接后会自动出现；删除过的设备点“重新获取”找回", fSub, new Rectangle(r.X, r.Y + S(82), r.Width, S(18)), theme.SubText, Center);
        }

        // ───────────────────────────── 文字、图标与颜色 ─────────────────────────────

        string Subtitle(DeviceBattery d)
        {
            History.Summary s;
            return Subtitle(d, summaries.TryGetValue(d.Id, out s) ? s.HoursLeft : -1);
        }

        /// <summary>名称下方的一行说明，空间有限，只写最有用的两项。</summary>
        internal static string Subtitle(DeviceBattery d, double hoursLeft)
        {
            string kind = KindName(d.Kind), via = string.IsNullOrEmpty(d.Connection) ? kind : d.Connection;
            string left = History.HoursText(hoursLeft);
            if (!d.HasBattery) return d.Charging ? "充电中" : via;
            if (d.Charging && d.StaleLevel) return "充电中 · 充电前电量";       // 说明这不是实时电量
            if (d.IsSystem) return d.Charging ? "电源已接通" : left != null ? "还能用" + left : "使用电池";
            if (d.Charging) return via + " · 充电中";
            if (d.IsLow) return left != null ? "该充电了 · 剩" + left : "该充电了 · " + via;
            return left != null ? via + " · 剩" + left : kind + " · " + via;
        }

        internal static string KindName(DeviceKind k)
        {
            switch (k)
            {
                case DeviceKind.Mouse: return "鼠标";
                case DeviceKind.Keyboard: return "键盘";
                case DeviceKind.Headset: return "耳机";
                case DeviceKind.Speaker: return "音箱";
                case DeviceKind.Gamepad: return "手柄";
                case DeviceKind.Phone: return "手机";
                case DeviceKind.Pen: return "触控笔";
                case DeviceKind.Laptop: return "电脑";
                default: return "设备";
            }
        }

        static string Glyph(DeviceKind k)
        {
            switch (k)
            {
                case DeviceKind.Mouse: return "\uE962";
                case DeviceKind.Keyboard: return "\uE765";
                case DeviceKind.Headset: return "\uE7F6";
                case DeviceKind.Speaker: return "\uE7F5";
                case DeviceKind.Gamepad: return "\uE7FC";
                case DeviceKind.Phone: return "\uE8EA";
                case DeviceKind.Pen: return "\uEDC6";
                case DeviceKind.Laptop: return "\uE7F8";
                default: return "\uE702";
            }
        }

        /// <summary>设备类型的标识色（图标用），刻意避开电量用的绿/黄/红，避免混淆。</summary>
        static Color KindColor(DeviceKind k)
        {
            switch (k)
            {
                case DeviceKind.Mouse: return Color.FromArgb(0x3B, 0x82, 0xF6);     // 蓝
                case DeviceKind.Keyboard: return Color.FromArgb(0x8B, 0x5C, 0xF6);  // 紫
                case DeviceKind.Headset: return Color.FromArgb(0xEC, 0x48, 0x99);   // 粉
                case DeviceKind.Speaker: return Color.FromArgb(0x06, 0xB6, 0xD4);   // 青
                case DeviceKind.Gamepad: return Color.FromArgb(0x63, 0x66, 0xF1);   // 靛
                case DeviceKind.Phone: return Color.FromArgb(0x0E, 0xA5, 0xE9);     // 天蓝
                case DeviceKind.Pen: return Color.FromArgb(0xD9, 0x46, 0xEF);       // 品红
                case DeviceKind.Laptop: return Color.FromArgb(0x14, 0xB8, 0xA6);    // 蓝绿
                default: return Color.FromArgb(0x64, 0x74, 0x8B);                   // 石板灰
            }
        }
    }

    /// <summary>让右键菜单与面板的深浅主题一致。</summary>
    sealed class MenuRenderer : ToolStripProfessionalRenderer
    {
        readonly Theme theme;

        public MenuRenderer(Theme t) : base(new Colors(t)) { theme = t; RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? theme.Text : Theme.Blend(theme.SubText, theme.Card, 0.6f);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = theme.SubText;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(theme.Accent, Math.Max(1.6f, r.Width / 9f)))
                e.Graphics.DrawLines(p, new[]
                {
                    new PointF(r.X + r.Width * 0.2f, r.Y + r.Height * 0.52f), new PointF(r.X + r.Width * 0.42f, r.Y + r.Height * 0.74f),
                    new PointF(r.X + r.Width * 0.82f, r.Y + r.Height * 0.28f)
                });
        }

        sealed class Colors : ProfessionalColorTable
        {
            readonly Theme t;
            public Colors(Theme theme) { t = theme; UseSystemColors = false; }
            public override Color ToolStripDropDownBackground { get { return t.Card; } }
            public override Color ImageMarginGradientBegin { get { return t.Card; } }
            public override Color ImageMarginGradientMiddle { get { return t.Card; } }
            public override Color ImageMarginGradientEnd { get { return t.Card; } }
            public override Color MenuBorder { get { return t.WindowBorder; } }
            public override Color MenuItemBorder { get { return t.Hover; } }
            public override Color MenuItemSelected { get { return t.Hover; } }
            public override Color MenuItemSelectedGradientBegin { get { return t.Hover; } }
            public override Color MenuItemSelectedGradientEnd { get { return t.Hover; } }
            public override Color SeparatorDark { get { return t.CardBorder; } }
            public override Color SeparatorLight { get { return t.CardBorder; } }
        }
    }
}
