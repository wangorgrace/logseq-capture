using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LogseqSync.Core;

namespace LogseqSync.Desktop;

// 桌面层窗口：WinForms 分层子窗体直接 GDI+ 画卡片，并用窗口区域（SetWindowRgn）裁成卡片形状，
// 这样壁纸原样透出，只有卡片盖在壁纸上，空白区域也不挡桌面右键/框选。
// 颜色/字号/间距按 awesome-design-md 的 Linear DESIGN.md 令牌取值。
internal sealed class DesktopWindow : Form
{
    // Linear DESIGN.md tokens
    private static readonly Color Surface1 = Color.FromArgb(0x0F, 0x10, 0x11);
    private static readonly Color Surface2 = Color.FromArgb(0x14, 0x15, 0x16);
    private static readonly Color Surface3 = Color.FromArgb(0x18, 0x19, 0x1A);
    private static readonly Color Hairline = Color.FromArgb(0x23, 0x25, 0x2A);
    private static readonly Color HairlineStrong = Color.FromArgb(0x34, 0x34, 0x3A);
    private static readonly Color Ink = Color.FromArgb(0xF7, 0xF8, 0xF8);
    private static readonly Color InkMuted = Color.FromArgb(0xD0, 0xD6, 0xE0);
    private static readonly Color InkSubtle = Color.FromArgb(0x8A, 0x8F, 0x98);
    private static readonly Color InkTertiary = Color.FromArgb(0x62, 0x66, 0x6D);
    private static readonly string[] Weekdays = ["一", "二", "三", "四", "五", "六", "日"];

    private const float IconReserve = 160;
    private const float RightReserve = 48;
    private const float Gap = 16;
    private const float CardPad = 24;
    private const float CardRadius = 12;

    private DesktopContent _content;
    private DesktopSnapshot? _snapshot;
    private string? _statusText;
    private bool _hasContent;
    private string _styleKey = "";
    private byte _alpha = 204;
    private Color _todayColor = Color.FromArgb(0x2E, 0x5A, 0x88);
    private Color _doNowColor = Color.FromArgb(0xA3, 0x38, 0x3C);
    private Color _scheduleColor = Color.FromArgb(0x5B, 0x4B, 0x9A);
    private Color _delegateColor = Color.FromArgb(0x99, 0x65, 0x2A);
    private Color _eliminateColor = Color.FromArgb(0x4A, 0x55, 0x68);
    private readonly List<(RectangleF Rect, float RadiusDip)> _areas = new();

    public DesktopMonitor Monitor { get; }

    public double DpiScale { get; }

    internal DesktopWindow(DesktopMonitor monitor)
    {
        Monitor = monitor;
        DpiScale = DesktopLayer.GetScale(monitor.Bounds);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Bounds = monitor.Bounds;
        BackColor = Color.Black;
        DoubleBuffered = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    internal bool EnsureHandle() => Handle != IntPtr.Zero;

    internal bool Attach(IntPtr host) => DesktopLayer.Attach(Handle, Monitor, host);

    internal void ShowContent(DesktopContent content, DesktopSnapshot? snapshot, string? statusText, CardStyle style)
    {
        var styleChanged = ApplyStyle(style);
        if (!styleChanged && _hasContent && content == _content && ReferenceEquals(snapshot, _snapshot) &&
            statusText == _statusText)
        {
            if (IsHandleCreated)
                DesktopLayer.SetOpacity(Handle, _alpha);
            return;
        }
        _content = content;
        _snapshot = snapshot;
        _statusText = statusText;
        _hasContent = true;
        if (IsHandleCreated)
        {
            DesktopLayer.SetOpacity(Handle, _alpha);
            Invalidate();
        }
    }

    private bool ApplyStyle(CardStyle style)
    {
        var opacity = CardStyle.NormalizeOpacity(style.OpacityPercent);
        var today = ParseColor(style.TodayColor, _todayColor);
        var doNow = ParseColor(style.DoNowColor, _doNowColor);
        var schedule = ParseColor(style.ScheduleColor, _scheduleColor);
        var delegateColor = ParseColor(style.DelegateColor, _delegateColor);
        var eliminate = ParseColor(style.EliminateColor, _eliminateColor);
        var key = $"{opacity}|{today.ToArgb():X8}|{doNow.ToArgb():X8}|{schedule.ToArgb():X8}|{delegateColor.ToArgb():X8}|{eliminate.ToArgb():X8}";
        if (key == _styleKey)
            return false;
        _styleKey = key;
        _alpha = (byte)Math.Round(opacity * 255 / 100.0);
        _todayColor = today;
        _doNowColor = doNow;
        _scheduleColor = schedule;
        _delegateColor = delegateColor;
        _eliminateColor = eliminate;
        return true;
    }

    private static Color ParseColor(string? hex, Color fallback)
    {
        var value = CardStyle.NormalizeColor(hex, "");
        if (value.Length == 7 && int.TryParse(value[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        return fallback;
    }

    protected override bool ShowWithoutActivation => true;

    // 分层样式写进 CreateParams：WinForms Show()/UpdateStyles 会按 CreateParams 重置 ExStyle
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00080000; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED
            return cp;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Color.Black);
        _areas.Clear();
        if (_hasContent)
        {
            g.SmoothingMode = SmoothingMode.None;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            var s = (float)DpiScale;
            var widthDip = Monitor.Bounds.Width / s;
            var heightDip = Monitor.Bounds.Height / s;
            var availLeft = IconReserve;
            var availWidth = Math.Max(0f, widthDip - RightReserve - IconReserve);

            if (_snapshot is null)
            {
                DrawHint(g, "无待显示内容", availLeft, availWidth, heightDip, s);
            }
            else
            {
                switch (_content)
                {
                    case DesktopContent.TodayTasks:
                    {
                        var h = TodayHeight(_snapshot, s);
                        var r = new RectangleF((availLeft + (availWidth - 480) / 2) * s, (heightDip * s - h) / 2, 480 * s, h);
                        PaintTodayCard(g, r, _snapshot, s);
                        break;
                    }
                    case DesktopContent.EisenhowerMatrix:
                    {
                        var m = MatrixMetrics(_snapshot, 420, s);
                        var x = (availLeft + (availWidth - m.Width / s) / 2) * s;
                        var y = (heightDip * s - m.Height) / 2;
                        PaintMatrix(g, x, y, _snapshot, m, s);
                        break;
                    }
                    case DesktopContent.Both:
                        PaintBoth(g, availLeft, availWidth, heightDip, s, _snapshot);
                        break;
                }
            }

            if (_statusText is not null)
                DrawStatus(g, _statusText, widthDip, heightDip, s);
        }
        ApplyRegion();
    }

    private void ApplyRegion()
    {
        var region = IntPtr.Zero;
        foreach (var (r, radiusDip) in _areas)
        {
            var radius = (int)Math.Round(radiusDip * DpiScale);
            var part = CreateRoundRectRgn(
                (int)Math.Floor(r.Left), (int)Math.Floor(r.Top),
                (int)Math.Ceiling(r.Right) + 1, (int)Math.Ceiling(r.Bottom) + 1,
                radius * 2, radius * 2);
            if (part == IntPtr.Zero)
                continue;
            if (region == IntPtr.Zero)
            {
                region = part;
                continue;
            }
            var merged = CreateRectRgn(0, 0, 0, 0);
            CombineRgn(merged, region, part, 2); // RGN_OR
            DeleteObject(region);
            DeleteObject(part);
            region = merged;
        }
        if (region == IntPtr.Zero)
            region = CreateRectRgn(0, 0, 0, 0);
        // 成功时系统接管 region；失败则自己释放
        if (SetWindowRgn(Handle, region, true) == 0)
            DeleteObject(region);
    }

    private void PaintBoth(Graphics g, float availLeft, float availWidth, float heightDip, float s, DesktopSnapshot snap)
    {
        var totalDip = Math.Min(1400f, Math.Max(640f, availWidth));
        var todayWDip = (float)Math.Round(totalDip * 0.34f);
        var matrixWDip = totalDip - todayWDip - Gap;
        var cellWDip = (float)Math.Floor((matrixWDip - Gap) / 2);
        var matrix = MatrixMetrics(snap, cellWDip, s);
        var todayH = Math.Max(TodayHeight(snap, s), matrix.Height);
        var x = (availLeft + (availWidth - totalDip) / 2) * s;
        var y = (heightDip * s - Math.Max(matrix.Height, todayH)) / 2;

        var todayRect = new RectangleF(x, y, todayWDip * s, todayH);
        PaintTodayCard(g, todayRect, snap, s);
        PaintMatrix(g, x + (todayWDip + Gap) * s, y + (todayH - matrix.Height) / 2, snap, matrix, s);
    }

    private sealed class MatrixBox
    {
        public float CellWidth;
        public float GapPx;
        public float Row1;
        public float Row2;
        public float Width => CellWidth * 2 + GapPx;
        public float Height => Row1 + GapPx + Row2;
    }

    private MatrixBox MatrixMetrics(DesktopSnapshot snap, float cellWidthDip, float s)
    {
        return new MatrixBox
        {
            CellWidth = cellWidthDip * s,
            GapPx = Gap * s,
            Row1 = Math.Max(QuadrantHeight(snap.DoNow, s), QuadrantHeight(snap.Schedule, s)),
            Row2 = Math.Max(QuadrantHeight(snap.Delegate, s), QuadrantHeight(snap.Eliminate, s)),
        };
    }

    private void PaintMatrix(Graphics g, float x, float y, DesktopSnapshot snap, MatrixBox m, float s)
    {
        var x2 = x + m.CellWidth + m.GapPx;
        var y2 = y + m.Row1 + m.GapPx;
        PaintQuadrant(g, new RectangleF(x, y, m.CellWidth, m.Row1), "重要·紧急", snap.DoNow, s, _doNowColor);
        PaintQuadrant(g, new RectangleF(x2, y, m.CellWidth, m.Row1), "重要·不紧急", snap.Schedule, s, _scheduleColor);
        PaintQuadrant(g, new RectangleF(x, y2, m.CellWidth, m.Row2), "不重要·紧急", snap.Delegate, s, _delegateColor);
        PaintQuadrant(g, new RectangleF(x2, y2, m.CellWidth, m.Row2), "不重要·不紧急", snap.Eliminate, s, _eliminateColor);
    }

    private static float TodayHeight(DesktopSnapshot snap, float s)
    {
        var limited = DesktopSnapshotBuilder.Limit(snap.TodayTasks, 8);
        var h = CardPad + 18 + 4 + 28 + 16;
        h += limited.Items.Count == 0 ? 24 : limited.Items.Count * 24;
        if (limited.HiddenCount > 0)
            h += 8 + 16;
        h += CardPad;
        return h * s;
    }

    private static float QuadrantHeight(IReadOnlyList<DesktopTaskItem> items, float s)
    {
        var limited = DesktopSnapshotBuilder.Limit(items, 4);
        var h = CardPad + 20 + 12;
        h += limited.Items.Count == 0 ? 20 : limited.Items.Count * 24;
        if (limited.HiddenCount > 0)
            h += 8 + 16;
        h += CardPad;
        return Math.Max(h * s, 132 * s);
    }

    private void PaintTodayCard(Graphics g, RectangleF r, DesktopSnapshot snap, float s)
    {
        DrawCard(g, r, s, _todayColor);
        var today = DateOnly.FromDateTime(DateTime.Now);
        var padX = CardPad * s;
        var x = r.X + padX;
        var w = Math.Max(0, r.Width - padX * 2);
        var y = r.Top + padX;

        DrawLine(g, DateHeader(today), 13, false, InkSubtle, new RectangleF(x, y, w, 18 * s), s);
        y += (18 + 4) * s;
        DrawLine(g, "今日任务", 22, true, Ink, new RectangleF(x, y, w - 80 * s, 28 * s), s);
        if (snap.TodayTasks.Count > 0)
            DrawCountPill(g, snap.TodayTasks.Count, r.Right - padX, y + 2 * s, 24 * s, s);
        y += (28 + 16) * s;

        var limited = DesktopSnapshotBuilder.Limit(snap.TodayTasks, 8);
        if (limited.Items.Count == 0)
        {
            DrawLine(g, "无", 14, false, InkSubtle, new RectangleF(x, y, w, 24 * s), s);
        }
        else
        {
            using var boxPen = new Pen(InkSubtle, Math.Max(1f, 1.2f * s));
            foreach (var task in limited.Items)
            {
                var box = new RectangleF(x, y + 6 * s, 12 * s, 12 * s);
                g.DrawRectangle(boxPen, box.X, box.Y, box.Width, box.Height);
                var overdue = task.DueDate is { } due && due < today;
                var dateW = overdue ? 56 * s : 0;
                DrawLine(g, task.Name, 16, false, InkMuted, new RectangleF(x + 20 * s, y, w - 20 * s - dateW, 24 * s), s);
                if (overdue)
                    DrawLine(g, task.DueDate!.Value.ToString("M-d"), 12, true, Ink,
                        new RectangleF(r.Right - padX - dateW, y, dateW, 24 * s), s, StringAlignment.Far);
                y += 24 * s;
            }
        }
        if (limited.HiddenCount > 0)
        {
            y += 8 * s;
            DrawLine(g, $"+{limited.HiddenCount} 项未显示", 12, false, InkTertiary, new RectangleF(x, y, w, 16 * s), s);
        }
    }

    private void PaintQuadrant(Graphics g, RectangleF r, string title, IReadOnlyList<DesktopTaskItem> items, float s, Color fill)
    {
        DrawCard(g, r, s, fill);
        var padX = CardPad * s;
        var x = r.X + padX;
        var w = Math.Max(0, r.Width - padX * 2);
        var y = r.Top + padX;

        DrawLine(g, title, 13, true, InkSubtle, new RectangleF(x, y, w - 64 * s, 20 * s), s);
        if (items.Count > 0)
            DrawCountPill(g, items.Count, r.Right - padX, y, 20 * s, s);
        y += (20 + 12) * s;

        var limited = DesktopSnapshotBuilder.Limit(items, 4);
        if (limited.Items.Count == 0)
        {
            DrawLine(g, "无", 14, false, InkSubtle, new RectangleF(x, y, w, 24 * s), s);
            y += 20 * s;
        }
        else
        {
            foreach (var item in limited.Items)
            {
                DrawLine(g, item.Name, 16, false, InkMuted, new RectangleF(x, y, w, 24 * s), s);
                y += 24 * s;
            }
        }
        if (limited.HiddenCount > 0)
        {
            y += 8 * s;
            DrawLine(g, $"+{limited.HiddenCount} 项未显示", 12, false, InkTertiary, new RectangleF(x, y, w, 16 * s), s);
        }
    }

    private void DrawHint(Graphics g, string text, float availLeft, float availWidth, float heightDip, float s)
    {
        var size = MeasureLine(g, text, 14, false, s);
        var w = size.Width + 40 * s;
        var h = 40 * s;
        var r = new RectangleF((availLeft + (availWidth - w / s) / 2) * s, (heightDip * s - h) / 2, w, h);
        DrawPill(g, r, s);
        DrawLine(g, text, 14, false, InkSubtle, r, s, StringAlignment.Center);
    }

    private void DrawStatus(Graphics g, string text, float widthDip, float heightDip, float s)
    {
        var size = MeasureLine(g, text, 13, false, s);
        var w = size.Width + 24 * s;
        var h = 32 * s;
        var r = new RectangleF((widthDip - 24 - w / s) * s, (heightDip - 72 - h / s) * s, w, h);
        DrawPill(g, r, s);
        DrawLine(g, text, 13, false, InkMuted, r, s, StringAlignment.Center);
    }

    private void DrawCountPill(Graphics g, int count, float right, float top, float height, float s)
    {
        var text = $"{count} 项";
        var size = MeasureLine(g, text, 12, false, s);
        var width = Math.Max(size.Width + 16 * s, 28 * s);
        var pill = new RectangleF(right - width, top + (height - 20 * s) / 2, width, 20 * s);
        using var path = RoundedRect(pill, 10 * s);
        using var fill = new SolidBrush(Surface3);
        g.FillPath(fill, path);
        DrawLine(g, text, 12, false, InkSubtle, pill, s, StringAlignment.Center);
    }

    private void DrawPill(Graphics g, RectangleF r, float s)
    {
        _areas.Add((r, r.Height / s / 2));
        using var path = RoundedRect(r, r.Height / 2);
        using var fill = new SolidBrush(Surface2);
        g.FillPath(fill, path);
        using var pen = new Pen(HairlineStrong, Math.Max(1f, s));
        g.DrawPath(pen, path);
    }

    private void DrawCard(Graphics g, RectangleF r, float s, Color fillColor)
    {
        _areas.Add((r, CardRadius));
        using var path = RoundedRect(r, CardRadius * s);
        using var fill = new SolidBrush(fillColor);
        g.FillPath(fill, path);
        using var pen = new Pen(Lighten(fillColor, 0.22f), Math.Max(1f, s));
        g.DrawPath(pen, path);
    }

    private static Color Lighten(Color color, float amount)
    {
        return Color.FromArgb(
            color.A,
            (int)Math.Min(255, color.R + (255 - color.R) * amount),
            (int)Math.Min(255, color.G + (255 - color.G) * amount),
            (int)Math.Min(255, color.B + (255 - color.B) * amount));
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Font CreateFont(float dipSize, bool bold, float scale) =>
        new("Microsoft YaHei UI", dipSize * scale, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);

    private static void DrawLine(Graphics g, string text, float dipSize, bool bold, Color color, RectangleF rect,
        float scale, StringAlignment align = StringAlignment.Near)
    {
        using var font = CreateFont(dipSize, bold, scale);
        using var brush = new SolidBrush(color);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap,
            Alignment = align,
            LineAlignment = StringAlignment.Center,
        };
        g.DrawString(text, font, brush, rect, format);
    }

    private static SizeF MeasureLine(Graphics g, string text, float dipSize, bool bold, float scale)
    {
        using var font = CreateFont(dipSize, bold, scale);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            FormatFlags = StringFormatFlags.NoWrap,
            Trimming = StringTrimming.None,
        };
        return g.MeasureString(text, font, 100000, format);
    }

    private static string DateHeader(DateOnly date) =>
        $"{date.Month}月{date.Day}日 周{Weekdays[((int)date.DayOfWeek + 6) % 7]}";

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int widthEllipse, int heightEllipse);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    private static extern int CombineRgn(IntPtr dest, IntPtr src1, IntPtr src2, int mode);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr windowHandle, IntPtr region, bool redraw);
}
