using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BatteryLevel
{
    /// <summary>从托盘弹出的电量面板。这里是窗口行为与交互，绘制在 PopupPaint.cs。</summary>
    sealed partial class PopupForm : Form
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int RegisterWindowMessage(string msg);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int param, ref int value, int flags);

        const int WM_DEVICECHANGE = 0x0219, WM_NCLBUTTONDOWN = 0x00A1, HTCAPTION = 2, SPI_GETCLIENTAREAANIMATION = 0x1042;
        const int ToastMs = 6000;
        public const string WindowTitle = "BatteryLevel · 设备电量";
        public static readonly int WM_SHOWME = RegisterWindowMessage("BatteryLevel.ShowPanel");

        readonly float scale;
        Theme theme;
        List<DeviceBattery> devices = new List<DeviceBattery>();
        readonly Dictionary<string, History.Summary> summaries = new Dictionary<string, History.Summary>();
        DateTime updated = DateTime.MinValue;
        bool scanning = true, rescanning;
        Screen screen;                       // 面板所在的屏幕，显示期间保持不变

        // 展开、键盘选中与悬停都按设备 ID 记录，刷新后列表对象会更换
        string expandedId, selectedId;
        string hoverKey;
        Point mouse = new Point(-1, -1);
        Point pressed;
        bool dragging;
        int scroll;

        ToolTip tip;
        ContextMenuStrip cardMenu;
        ToolStripMenuItem miRename, miReset;
        DeviceBattery menuDevice;
        TextBox editor;
        DeviceBattery editing;

        DeviceBattery removed;               // 刚删除的设备，提示条消失前可以撤销
        Timer toastTimer;

        // 动画：电量填充从当前值过渡到目标值；扫描时刷新图标旋转
        readonly Dictionary<string, float> shown = new Dictionary<string, float>();
        Timer anim;
        float spin;

        public DateTime LastHidden = DateTime.MinValue;
        public event EventHandler DeviceRenamed;
        public event EventHandler RefreshRequested;
        public event EventHandler RescanRequested;
        public event EventHandler DeviceRemoved;
        public event Action<DeviceBattery> DeviceRestored;
        public event EventHandler DevicesChanged;
        public event EventHandler ShowRequested;
        public event Action<Point> SettingsRequested;    // 参数为菜单弹出位置（屏幕坐标）

        public PopupForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            Text = WindowTitle;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            CreateFonts();
            anim = new Timer();
            anim.Interval = 15;
            anim.Tick += delegate { Animate(); };
            toastTimer = new Timer();
            toastTimer.Interval = ToastMs;
            toastTimer.Tick += delegate { ClearToast(); };
            ApplyTheme();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                anim.Dispose();
                toastTimer.Dispose();
                if (focusWatch != null) focusWatch.Dispose();
                if (tip != null) tip.Dispose();
                if (cardMenu != null) cardMenu.Dispose();
            }
            base.Dispose(disposing);
        }

        int S(float v) { return (int)Math.Round(v * scale); }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80;          // WS_EX_TOOLWINDOW：不出现在 Alt+Tab
                cp.ClassStyle |= 0x20000;    // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDwm();
        }

        void ApplyDwm()
        {
            if (!IsHandleCreated) return;
            try
            {
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(Handle, 33, ref round, 4);
                int dark = theme.Dark ? 1 : 0;
                DwmSetWindowAttribute(Handle, 20, ref dark, 4);
                int border = ColorTranslator.ToWin32(theme.WindowBorder);
                DwmSetWindowAttribute(Handle, 34, ref border, 4);
            }
            catch { } // Win10 无此 API 时忽略
        }

        public void ApplyTheme() { ApplyTheme(Theme.Current()); }

        internal void ApplyTheme(Theme t)
        {
            theme = t;
            BackColor = theme.Background;
            ToolStripManager.Renderer = new MenuRenderer(theme);
            ApplyDwm();
            Invalidate();
        }

        public void SetScanning(bool rescan)
        {
            scanning = true;
            rescanning = rescan;
            StartAnimation();
            Invalidate();
        }

        public void SetDevices(List<DeviceBattery> list)
        {
            devices = list;
            updated = DateTime.Now;
            scanning = false;
            rescanning = false;
            summaries.Clear();
            long now = History.Unix(updated);
            foreach (var d in list) summaries[d.Id] = History.Summarize(d, now);
            Relayout();
        }

        /// <summary>设备或展开状态变化后重新计算布局与窗口大小。</summary>
        public void Relayout()
        {
            if (Visible) Place(); else UpdateRows();
            if (editor != null) PlaceEditor();
            StartAnimation();
            Invalidate();
        }

        // ───────────────────────────── 显示与位置 ─────────────────────────────

        Timer focusWatch;
        DateTime shownAt;
        bool wasForeground;

        /// <summary>开机自启动时直接显示已固定的面板，不抢走用户正在使用的窗口的焦点。</summary>
        protected override bool ShowWithoutActivation { get { return quiet; } }
        bool quiet;

        public void ShowPanel() { ShowPanel(null, false); }

        /// <param name="expand">要展开的设备，null 表示都收起。</param>
        /// <param name="quietly">不获取焦点。</param>
        public void ShowPanel(DeviceBattery expand, bool quietly)
        {
            if (!Visible)
            {
                screen = Settings.Pinned && Settings.PinX != int.MinValue
                    ? Screen.FromPoint(new Point(Settings.PinX, Settings.PinY)) : Screen.FromPoint(Cursor.Position);
                shown.Clear();
                scroll = 0;
                expandedId = selectedId = null;
            }
            if (expand != null) expandedId = expand.Id;
            Place();
            if (expand != null) Reveal(expand.Id);
            quiet = quietly;
            Show();
            quiet = false;
            StartAnimation();
            if (quietly) return;
            Activate();
            SetForegroundWindow(Handle);
            // 系统有时不允许抢占前台（此时收不到失焦事件），因此轮询前台窗口兜底：
            // 曾在前台后又失去 → 收起；始终未进入前台 → 8 秒后收起
            if (focusWatch == null)
            {
                focusWatch = new Timer();
                focusWatch.Interval = 500;
                focusWatch.Tick += delegate
                {
                    if (!Visible) { focusWatch.Stop(); return; }
                    if (GetForegroundWindow() == Handle) { wasForeground = true; return; }
                    if (Settings.Pinned) return;
                    if (wasForeground || (DateTime.Now - shownAt).TotalSeconds > 8) HidePanel();
                };
            }
            shownAt = DateTime.Now;
            wasForeground = false;
            focusWatch.Start();
        }

        void Place()
        {
            if (screen == null) screen = Screen.FromPoint(Cursor.Position);
            var wa = screen.WorkingArea;
            var b = screen.Bounds;
            int w = S(LogicalWidth), m = S(12);
            int h = Math.Min(S(HeaderH) + MeasureContent() + S(FooterH), wa.Height - 2 * m);
            int x, y;
            if (Settings.Pinned && Settings.PinX != int.MinValue)
            {
                // 固定时保持左上角不动，只在超出屏幕时收回来
                x = Math.Max(wa.Left, Math.Min(Settings.PinX, wa.Right - w));
                y = Math.Max(wa.Top, Math.Min(Settings.PinY, wa.Bottom - h));
            }
            else if (wa.Left > b.Left) { x = wa.Left + m; y = wa.Bottom - h - m; }    // 任务栏在左
            else if (wa.Top > b.Top) { x = wa.Right - w - m; y = wa.Top + m; }        // 任务栏在上
            else { x = wa.Right - w - m; y = wa.Bottom - h - m; }                     // 底部 / 右侧
            Bounds = new Rectangle(x, y, w, h);
            UpdateRows();
            Invalidate();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!Settings.Pinned) HidePanel();
        }

        public void HidePanel()
        {
            if (!Visible) return;
            EndRename(true);
            ClearToast();
            if (focusWatch != null) focusWatch.Stop();
            anim.Stop();
            Hide();
            LastHidden = DateTime.Now;
            Memory.Trim();
        }

        void TogglePin()
        {
            Settings.Pinned = !Settings.Pinned;
            Settings.PinX = Settings.Pinned ? Left : int.MinValue;
            Settings.PinY = Settings.Pinned ? Top : int.MinValue;
            Settings.Save();
            Place();
        }

        /// <summary>拖动标题区移动面板；移动后自动固定，否则一失焦就会收起。</summary>
        void DragPanel()
        {
            var from = Location;
            HideTip();
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
            if (Location == from) return;
            screen = Screen.FromControl(this);
            Settings.Pinned = true;
            Settings.PinX = Left;
            Settings.PinY = Top;
            Settings.Save();
            Place();
        }

        // ───────────────────────────── 动画 ─────────────────────────────

        static bool AnimationsEnabled()
        {
            int on = 1;
            return !SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, ref on, 0) || on != 0;
        }

        void StartAnimation()
        {
            if (!Visible) return;
            if (AnimationsEnabled()) { anim.Start(); return; }
            foreach (var d in devices) shown[d.Id] = d.Level;
            spin = 0;
        }

        void Animate()
        {
            bool busy = false;
            foreach (var d in devices)
            {
                if (!d.HasBattery) continue;
                float v = ShownLevel(d), to = d.Level;
                if (v == to) { shown[d.Id] = to; continue; }
                v += (to - v) * 0.16f;
                if (Math.Abs(to - v) < 0.4f) v = to; else busy = true;
                shown[d.Id] = v;
            }
            if (scanning || spin > 0)
            {
                spin += 9;
                if (spin >= 360) spin = 0;           // 扫描结束后转完这一圈再停
                busy = busy || scanning || spin > 0;
            }
            if (!busy) anim.Stop();
            Invalidate();
        }

        float ShownLevel(DeviceBattery d)
        {
            float v;
            return shown.TryGetValue(d.Id, out v) ? v : 0;
        }

        // ───────────────────────────── 键盘 ─────────────────────────────

        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            if (editor != null) return base.ProcessCmdKey(ref msg, keys);   // 正在编辑名称，按键交给输入框
            var d = Find(selectedId);
            switch (keys)
            {
                case Keys.Escape: HidePanel(); return true;
                case Keys.F5: Raise(RefreshRequested); return true;
                case Keys.Down: Select(1); return true;
                case Keys.Up: Select(-1); return true;
                case Keys.Tab: Select(1); return true;
                case Keys.Shift | Keys.Tab: Select(-1); return true;
                case Keys.Enter:
                case Keys.Space: if (d != null) Toggle(d); return true;
                case Keys.F2: if (d != null) BeginRename(d); return true;
                case Keys.Delete: if (d != null) Remove(d); return true;
                case Keys.Control | Keys.Z: UndoRemove(); return true;
            }
            return base.ProcessCmdKey(ref msg, keys);
        }

        DeviceBattery Find(string id) { return id == null ? null : devices.Find(d => d.Id == id); }

        void Select(int step)
        {
            if (devices.Count == 0) return;
            int i = devices.FindIndex(d => d.Id == selectedId);
            i = i < 0 ? (step > 0 ? 0 : devices.Count - 1) : (i + step + devices.Count) % devices.Count;
            selectedId = devices[i].Id;
            Reveal(selectedId);
            AccessibilityNotifyClients(AccessibleEvents.Focus, i);
            Invalidate();
        }

        // ───────────────────────────── 鼠标 ─────────────────────────────

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging && (Math.Abs(e.X - pressed.X) > S(4) || Math.Abs(e.Y - pressed.Y) > S(4)))
            {
                dragging = false;
                DragPanel();
                return;
            }
            mouse = e.Location;
            var z = ZoneAt(mouse);
            string key = z == null ? null : z.Key;
            if (key != hoverKey)
            {
                hoverKey = key;
                Cursor = z != null && z.Click != null ? Cursors.Hand : Cursors.Default;
                HideTip();
                if (z != null && z.Tip != null)
                {
                    if (tip == null) tip = new ToolTip();
                    int tw = TextRenderer.MeasureText(z.Tip, SystemFonts.StatusFont).Width + S(8);
                    tip.Show(z.Tip, this, Math.Max(S(4), Math.Min(z.R.Left, Width - tw - S(4))), z.R.Bottom + S(4), 3500);
                }
                Invalidate();
            }
            else if (z != null && z.Live) Invalidate(z.R);      // 曲线上的读数跟随鼠标
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            mouse = new Point(-1, -1);
            if (hoverKey == null) return;
            hoverKey = null;
            HideTip();
            Invalidate();
        }

        void HideTip() { if (tip != null) tip.Hide(this); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            pressed = e.Location;
            dragging = e.Button == MouseButtons.Left && e.Y < S(HeaderH) && ZoneAt(e.Location) == null;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            dragging = false;
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Right)
            {
                var row = RowAt(e.Location);
                if (row != null) ShowCardMenu(row.D, e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            if (editor != null) { EndRename(true); return; }
            selectedId = null;
            var z = ZoneAt(e.Location);
            if (z != null && z.Click != null) z.Click();
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            var z = ZoneAt(e.Location);
            var row = RowAt(e.Location);
            if (row != null && z != null && z.Key == "row:" + row.D.Id) BeginRename(row.D);
            else if (z != null && z.Click != null) z.Click();       // 连续点按钮时不丢掉第二次
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollTo(scroll - e.Delta * S(60) / 120);
        }

        void ScrollTo(int y)
        {
            y = Math.Max(0, Math.Min(y, contentH - ViewHeight));
            if (y == scroll) return;
            scroll = y;
            UpdateRows();
            if (editor != null) PlaceEditor();
            Invalidate();
        }

        /// <summary>滚动到能完整看到该设备。</summary>
        void Reveal(string id)
        {
            var row = rows.Find(r => r.D.Id == id);
            if (row == null) return;
            int top = S(HeaderH), bottom = top + ViewHeight;
            if (row.R.Top < top) ScrollTo(scroll - (top - row.R.Top));
            else if (row.R.Bottom > bottom) ScrollTo(scroll + Math.Min(row.R.Bottom - bottom, row.R.Top - top));
        }

        // ───────────────────────────── 设备操作 ─────────────────────────────

        void Toggle(DeviceBattery d)
        {
            expandedId = expandedId == d.Id ? null : d.Id;
            Relayout();
            Reveal(d.Id);
        }

        void ShowCardMenu(DeviceBattery d, Point p)
        {
            if (cardMenu == null)
            {
                cardMenu = new ContextMenuStrip();
                miRename = new ToolStripMenuItem("重命名…", null, delegate { if (menuDevice != null) BeginRename(menuDevice); });
                miRename.ShortcutKeyDisplayString = "F2";
                miReset = new ToolStripMenuItem("恢复默认名称", null, delegate
                {
                    if (menuDevice == null) return;
                    Aliases.RemoveFor(menuDevice);
                    Raise(DeviceRenamed);
                });
                var miDelete = new ToolStripMenuItem("删除设备", null, delegate { if (menuDevice != null) Remove(menuDevice); });
                miDelete.ShortcutKeyDisplayString = "Del";
                cardMenu.Items.Add(miRename);
                cardMenu.Items.Add(miReset);
                cardMenu.Items.Add(new ToolStripSeparator());
                cardMenu.Items.Add(miDelete);
            }
            HideTip();
            menuDevice = d;
            miReset.Enabled = d.Name != d.DefaultName;
            miReset.ToolTipText = d.DefaultName;
            cardMenu.Show(this, p);
        }

        void Remove(DeviceBattery d)
        {
            EndRename(false);
            HiddenDevices.Hide(d);
            removed = d;
            toastTimer.Stop();
            toastTimer.Start();
            if (selectedId == d.Id) selectedId = null;
            Raise(DeviceRemoved);
        }

        void UndoRemove()
        {
            if (removed == null) return;
            var d = removed;
            HiddenDevices.Unhide(d);
            ClearToast();
            if (DeviceRestored != null) DeviceRestored(d);
        }

        void ClearToast()
        {
            toastTimer.Stop();
            if (removed == null) return;
            removed = null;
            Invalidate();
        }

        void BeginRename(DeviceBattery d)
        {
            EndRename(true);
            Reveal(d.Id);
            if (rows.Find(r => r.D.Id == d.Id) == null) return;
            HideTip();
            editing = d;
            editor = new TextBox();
            editor.BorderStyle = BorderStyle.FixedSingle;
            editor.Font = fName;
            editor.BackColor = theme.Card;
            editor.ForeColor = theme.Text;
            editor.MaxLength = 40;
            editor.Text = d.Name;
            editor.AccessibleName = "设备名称";
            editor.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; EndRename(true); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; EndRename(false); }
            };
            editor.LostFocus += delegate { if (IsHandleCreated) BeginInvoke(new Action(delegate { EndRename(true); })); };
            PlaceEditor();
            Controls.Add(editor);
            editor.Focus();
            editor.SelectAll();
            Invalidate();
        }

        void PlaceEditor()
        {
            var row = rows.Find(r => r.D.Id == editing.Id);
            if (row == null) { editor.Visible = false; return; }
            int h = editor.PreferredHeight;
            editor.Bounds = new Rectangle(row.Name.X - S(4), row.Name.Y + (row.Name.Height - h) / 2, row.Name.Width + S(4), h);
        }

        void EndRename(bool commit)
        {
            if (editor == null) return;
            var box = editor; var d = editing;
            editor = null; editing = null;
            if (commit)
            {
                var text = box.Text.Trim();
                // 输入为空或与默认名相同，即视为清除别名
                if (text.Length == 0 || text == d.DefaultName) Aliases.RemoveFor(d);
                else if (text != d.Name) Aliases.Set(d.Id, text);
            }
            Controls.Remove(box);
            box.Dispose();
            Raise(DeviceRenamed);
        }

        void Raise(EventHandler h) { if (h != null) h(this, EventArgs.Empty); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DEVICECHANGE) Raise(DevicesChanged);
            else if (m.Msg == WM_SHOWME && WM_SHOWME != 0) Raise(ShowRequested);
            base.WndProc(ref m);
        }

        // ───────────────────────────── 屏幕阅读器 ─────────────────────────────
        // 面板是自绘的，屏幕阅读器看不到其中的文字，因此把每台设备作为列表项提供给它

        protected override AccessibleObject CreateAccessibilityInstance() { return new PanelAccessible(this); }

        sealed class PanelAccessible : ControlAccessibleObject
        {
            readonly PopupForm form;
            public PanelAccessible(PopupForm f) : base(f) { form = f; }
            public override AccessibleRole Role { get { return AccessibleRole.List; } }
            public override string Name { get { return "设备电量，" + form.Headline(); } }
            public override int GetChildCount() { return form.rows.Count; }
            public override AccessibleObject GetChild(int i) { return i >= 0 && i < form.rows.Count ? new RowAccessible(form, form.rows[i]) : null; }
            public override AccessibleObject GetFocused()
            {
                var row = form.rows.Find(r => r.D.Id == form.selectedId);
                return row == null ? null : new RowAccessible(form, row);
            }
        }

        sealed class RowAccessible : AccessibleObject
        {
            readonly PopupForm form;
            readonly Row row;
            public RowAccessible(PopupForm f, Row r) { form = f; row = r; }
            public override AccessibleObject Parent { get { return form.AccessibilityObject; } }
            public override AccessibleRole Role { get { return AccessibleRole.ListItem; } }
            public override Rectangle Bounds { get { return form.RectangleToScreen(row.R); } }
            public override string DefaultAction { get { return form.expandedId == row.D.Id ? "收起" : "展开"; } }
            public override void DoDefaultAction() { form.Toggle(row.D); }
            public override string Name
            {
                get { return row.D.Name + "，" + KindName(row.D.Kind) + "，" + (row.D.HasBattery ? row.D.Level + "%" : "未提供电量") + "，" + form.Subtitle(row.D); }
            }
            public override AccessibleStates State
            {
                get
                {
                    var s = AccessibleStates.Focusable | AccessibleStates.Selectable;
                    s |= form.expandedId == row.D.Id ? AccessibleStates.Expanded : AccessibleStates.Collapsed;
                    if (form.selectedId == row.D.Id) s |= AccessibleStates.Focused | AccessibleStates.Selected;
                    return s;
                }
            }
        }
    }
}
