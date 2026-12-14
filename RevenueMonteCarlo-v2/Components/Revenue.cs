using System;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Linq;

class RoundButton : Button
{
    readonly Timer fade = new Timer { Interval = 15 };
    float glow; bool hover;
    public RoundButton()
    {
        DoubleBuffered = true;
        fade.Tick += delegate {
            float target = hover ? 1 : 0; glow += (target - glow) * 0.20f;
            if (Math.Abs(target - glow) < 0.008f) { glow = target; fade.Stop(); }
            Invalidate();
        };
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; fade.Start(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; fade.Start(); }
    protected override void Dispose(bool disposing) { if (disposing) fade.Dispose(); base.Dispose(disposing); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 10 || Height < 10) return;
        var g = e.Graphics; g.Clear(Parent == null ? Color.White : Parent.BackColor);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Color a = BackColor, b = FlatAppearance.MouseOverBackColor;
        Color fill = Color.FromArgb((int)(a.R + (b.R - a.R) * glow), (int)(a.G + (b.G - a.G) * glow), (int)(a.B + (b.B - a.B) * glow));
        float k = 2 * (1 - glow) + 0.6f, w = Width - 2 * k, h = Height - 2 * k, d = Math.Min(16, h);
        using (var path = new System.Drawing.Drawing2D.GraphicsPath())
        using (var brush = new SolidBrush(fill))
        {
            path.AddArc(k, k, d, d, 180, 90); path.AddArc(k + w - d, k, d, d, 270, 90);
            path.AddArc(k + w - d, k + h - d, d, d, 0, 90); path.AddArc(k, k + h - d, d, d, 90, 90);
            path.CloseFigure(); g.FillPath(brush, path);
        }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -6, -5), ForeColor, fill);
    }
}

class Forecast
{
    public const int Days = 30;
    public const double Spread = 35;
    public readonly double Mean, Success, Min, Max, StdDev, Median, P25, P75, BestDayAvg, WorstDayAvg;
    public readonly long[] Histogram;           // counts per bucket of monthly revenue
    public readonly double BucketWidth;
    public readonly double[] DailyMean;         // average revenue per calendar day across all runs
    public readonly double[] WeeklyTotals;      // average weekly totals (4 weeks + tail)
    public readonly int WorstRunDay, BestRunDay; // worst/best single simulated days (revenue)
    public readonly double WorstRunTotal, BestRunTotal;

    public Forecast(double demand, double price, double goal, int count, Random random)
    {
        var totals = new double[count];
        var daySum = new double[Days];
        double bestDay = double.MinValue, worstDay = double.MaxValue;
        int bestDayIdx = 0, worstDayIdx = 0;
        double sum = 0, sumSq = 0;
        int hits = 0;
        double minVal = double.MaxValue, maxVal = double.MinValue;
        for (int run = 0; run < count; run++)
        {
            double total = 0;
            for (int day = 0; day < Days; day++)
            {
                int q;
                do
                {
                    double u1 = 1 - random.NextDouble(), u2 = random.NextDouble();
                    double z = Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
                    q = (int)Math.Round(demand + Spread * z, MidpointRounding.AwayFromZero);
                } while (q <= 0);
                double rev = q * price;
                total += rev;
                daySum[day] += rev;
                if (rev > bestDay) { bestDay = rev; bestDayIdx = day + 1; }
                if (rev < worstDay) { worstDay = rev; worstDayIdx = day + 1; }
            }
            totals[run] = total;
            sum += total;
            sumSq += total * total;
            if (total >= goal) hits++;
            if (total < minVal) minVal = total;
            if (total > maxVal) maxVal = total;
        }
        Mean = sum / count;
        double variance = Math.Max(0, sumSq / count - Mean * Mean);
        StdDev = Math.Sqrt(variance);
        Min = minVal;
        Max = maxVal;
        Success = 100.0 * hits / count;

        var daily = new double[Days];
        for (int day = 0; day < Days; day++) daily[day] = daySum[day] / count;
        DailyMean = daily;
        WeeklyTotals = new double[5];
        for (int day = 0; day < Days; day++) WeeklyTotals[Math.Min(4, day / 7)] += DailyMean[day];

        Array.Sort(totals);
        Median = Percentile(totals, 0.50);
        P25 = Percentile(totals, 0.25);
        P75 = Percentile(totals, 0.75);
        BestRunTotal = totals[count - 1];
        WorstRunTotal = totals[0];
        BestRunDay = bestDayIdx; WorstRunDay = worstDayIdx;
        BestDayAvg = bestDay; WorstDayAvg = worstDay;

        int buckets = Math.Min(24, Math.Max(8, (int)Math.Round(Math.Sqrt(count))));
        BucketWidth = (Max - Min) / buckets;
        var hist = new long[buckets];
        for (int i = 0; i < count; i++)
        {
            int b = BucketWidth <= 0 ? 0 : (int)((totals[i] - Min) / BucketWidth);
            if (b >= buckets) b = buckets - 1; if (b < 0) b = 0;
            hist[b]++;
        }
        Histogram = hist;
    }

    static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 0) return 0;
        double idx = p * (sorted.Length - 1);
        int lo = (int)Math.Floor(idx), hi = (int)Math.Ceiling(idx);
        return lo == hi ? sorted[lo] : sorted[lo] + (idx - lo) * (sorted[hi] - sorted[lo]);
    }
}

class HistogramView : Panel
{
    static string FmtMln(double v) { return (v / 1e6).ToString("N1", System.Globalization.CultureInfo.GetCultureInfo("ru-RU")) + " млн ₽"; }
    public long[] Counts;
    public double Lo, Hi, Marker = double.NaN;
    public HistogramView() { DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Color.White);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        if (Counts == null || Counts.Length == 0 || Width < 20 || Height < 20) return;
        int padL = 8, padR = 8, padT = 14, padB = 20;
        int w = Width - padL - padR, h = Height - padT - padB;
        long maxC = 1; foreach (long c in Counts) if (c > maxC) maxC = c;
        float bw = (float)w / Counts.Length;
        using (var fill = new SolidBrush(Color.FromArgb(60, 200, 140)))
        using (var edge = new Pen(Color.FromArgb(20, 130, 90), 1f))
            for (int i = 0; i < Counts.Length; i++)
            {
                float bh = (float)(h * (double)Counts[i] / maxC);
                var r = new RectangleF(padL + i * bw + 1, padT + h - bh, Math.Max(1, bw - 2), bh);
                g.FillRectangle(fill, r); g.DrawRectangle(edge, r.X, r.Y, r.Width, r.Height);
            }
        using (var pen = new Pen(Color.FromArgb(120, 120, 120)))
        { g.DrawLine(pen, padL, padT + h, padL + w, padT + h); g.DrawLine(pen, padL, padT, padL, padT + h); }
        if (!double.IsNaN(Marker) && Hi > Lo)
        {
            float x = padL + (float)((Marker - Lo) / (Hi - Lo)) * w;
            using (var p = new Pen(Color.DarkRed, 1.6f))
            {
                p.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                g.DrawLine(p, x, padT - 6, x, padT + h);
            }
            using (var f = new Font("Times New Roman", 8f))
            using (var br = new SolidBrush(Color.DarkRed))
                g.DrawString("план", f, br, x + 3, padT - 12);
        }
        using (var f = new Font("Times New Roman", 8f))
        using (var br = new SolidBrush(Color.FromArgb(70, 70, 70)))
        {
            g.DrawString(FmtMln(Lo), f, br, padL, padT + h + 2);
            var size = g.MeasureString(FmtMln(Hi), f);
            g.DrawString(FmtMln(Hi), f, br, Width - padR - size.Width, padT + h + 2);
            g.DrawString("Распределение месячной выручки по прогонам", f, br, padL + 4, 1);
        }
    }
}

class RevenueWindow : Form
{
    readonly FlowLayoutPanel page = new FlowLayoutPanel();
    readonly Dictionary<int, Font> fonts = new Dictionary<int, Font>();
    readonly List<TextBox> fields = new List<TextBox>();
    string[] saved = { "260", "610", "4500000", "1000" };
    readonly Random random = new Random();
    Label notice; Forecast result; bool busy; double target;
    float zoom;

    string Asset(string name) { return System.IO.Path.Combine(Application.StartupPath, "..", "Components", name); }

    Font Face(int pts, bool bold)
    {
        int n = (int)Math.Round(pts * zoom * 4); int key = bold ? -n : n;
        if (!fonts.ContainsKey(key)) fonts[key] = new Font("Times New Roman", n / 4f, bold ? FontStyle.Bold : FontStyle.Regular);
        return fonts[key];
    }

    int Px(int n) { return (int)Math.Round(n * zoom); }

    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        try { Application.Run(new RevenueWindow()); }
        catch (Exception ex) { MessageBox.Show("Распакуйте архив целиком и повторите запуск. " + ex.Message, "Ошибка запуска", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    public RevenueWindow()
    {
        AutoScaleMode = AutoScaleMode.None; Text = "Выручка предприятия"; BackColor = Color.White;
        MinimumSize = new Size(650, 520); ClientSize = new Size(800, 730); StartPosition = FormStartPosition.CenterScreen;
        Icon = new Icon(Asset("Revenue.ico")); page.BackColor = Color.White; page.Dock = DockStyle.Fill;
        page.AutoScroll = true; page.FlowDirection = FlowDirection.TopDown; page.WrapContents = false;
        Controls.Add(page);
        ClientSizeChanged += delegate { Fit(); };
        Inputs();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) foreach (Font f in fonts.Values) f.Dispose();
    }

    void Fit()
    {
        zoom = (float)Math.Max(.85, Math.Min(2, Math.Min(ClientSize.Width / 780.0, ClientSize.Height / 690.0)));
        page.SuspendLayout();
        page.Padding = new Padding(Px(28));
        int w = Math.Max(300, page.ClientSize.Width - Px(66) - 18);
        foreach (Control item in page.Controls)
        {
            if (item is HistogramView) continue;
            item.Width = w;
            item.Margin = new Padding(0, Px(4), 0, Px(5));
            string kind = item.Tag as string;
            item.Font = Face(kind == "head" ? 24 : kind == "section" ? 14 : kind == "card" ? 13 : 12, kind == "head" || kind == "section" || kind == "cardTitle");
            if (item is Label) { item.MaximumSize = new Size(w, 0); item.MinimumSize = new Size(w, 0); }
            else if (item is Button) item.Height = Px(44);
            else if (item is PictureBox) item.Size = new Size(Px(54), Px(54));
            else if (item is Panel) { item.Width = w; }
        }
        var histo = page.Controls.OfType<HistogramView>().FirstOrDefault();
        if (histo != null) { histo.Width = w; histo.Height = Px(170); histo.Invalidate(); }
        page.ResumeLayout(true);
    }

    void Reset(string title)
    {
        Text = "Выручка предприятия — " + title;
        page.SuspendLayout(); fields.Clear();
        while (page.Controls.Count > 0) page.Controls[0].Dispose();
        page.AutoScrollPosition = Point.Empty;
    }

    void Ready() { Fit(); page.ResumeLayout(true); page.AutoScrollPosition = Point.Empty; }

    Label Line(string text, string kind = "", Color? back = null, Color? fore = null)
    {
        var l = new Label
        {
            Text = text,
            Tag = kind,
            AutoSize = true,
            ForeColor = fore ?? Color.FromArgb(22, 48, 37),
            BackColor = back ?? (kind == "section" ? Color.Chartreuse : Color.White),
            Padding = kind == "section" ? new Padding(Px(10), Px(6), Px(10), Px(6)) : new Padding(0, Px(2), 0, Px(2))
        };
        page.Controls.Add(l); return l;
    }

    Panel Card(string title, string body, Color? accent = null)
    {
        var panel = new Panel { Tag = "card", BackColor = Color.FromArgb(247, 252, 249), Padding = new Padding(Px(14)) };
        panel.Paint += delegate (object s, PaintEventArgs e) {
            using (var pen = new Pen(accent ?? Color.FromArgb(190, 230, 210), 1.2f))
                e.Graphics.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
        };
        var t = new Label
        {
            Text = title,
            Tag = "cardTitle",
            AutoSize = false,
            Dock = DockStyle.Top,
            Height = Px(24),
            Font = Face(14, true),
            ForeColor = Color.FromArgb(15, 90, 60)
        };
        var b = new Label
        {
            Text = body,
            AutoSize = false,
            Dock = DockStyle.Fill,
            Font = Face(12, false),
            ForeColor = Color.FromArgb(35, 55, 45),
            Padding = new Padding(0, Px(4), 0, 0)
        };
        panel.Controls.Add(b); panel.Controls.Add(t);
        panel.Height = Px(48) + TextRenderer.MeasureText(body, b.Font, new Size(panel.Width - Px(28), 0), TextFormatFlags.WordBreak).Height;
        page.Controls.Add(panel);
        return panel;
    }

    Button ActionButton(string caption, Action action, bool main)
    {
        var b = new RoundButton
        {
            Text = caption,
            FlatStyle = FlatStyle.Flat,
            BackColor = main ? Color.MediumSpringGreen : Color.Chartreuse,
            Cursor = Cursors.Hand
        };
        b.FlatAppearance.MouseOverBackColor = main ? Color.FromArgb(0, 227, 140) : Color.MediumSpringGreen;
        b.Click += delegate { action(); }; page.Controls.Add(b); return b;
    }

    void Inputs()
    {
        Reset("Параметры расчёта");
        var logo = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, Image = Image.FromFile(Asset("Revenue.png")) };
        logo.Disposed += delegate { logo.Image.Dispose(); }; page.Controls.Add(logo);
        Line("Прогноз выручки", "head");
        Line("Метод Монте-Карло   ·   Один товар   ·   30 дней", "section");
        Line("Каждый прогон моделирует месяц продаж. Цена фиксирована, ежедневный поток покупателей меняется. Стандартное отклонение потока в примере — 35 чел./день.");
        string[] labels = {
            "Средний поток, чел./день (от 1 до 100 000)",
            "Цена продажи, ₽ за единицу",
            "Плановая выручка за месяц, ₽",
            "Количество прогонов (от 2 до 100 000)"
        };
        for (int i = 0; i < 4; i++)
        {
            Line(labels[i]);
            var field = new TextBox { Text = saved[i], AccessibleName = labels[i], MaxLength = 24 };
            fields.Add(field); page.Controls.Add(field);
        }
        notice = Line("");
        var runBtn = ActionButton("Рассчитать прогноз", Calculate, true); AcceptButton = runBtn;
        var helpBtn = new RoundButton
        {
            Text = "ℹ  Справка",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(225, 245, 235),
            ForeColor = Color.FromArgb(15, 90, 60),
            Cursor = Cursors.Hand
        };
        helpBtn.FlatAppearance.MouseOverBackColor = Color.FromArgb(190, 235, 210);
        helpBtn.Click += delegate { ShowHelp(); };
        page.Controls.Add(helpBtn);
        Card("Как считается прогноз",
            "Модель использует нормальное распределение (Box–Muller) для ежедневного числа покупателей. " +
            "Для каждого из прогонов суммируется выручка за 30 дней: Q_день × Цена. " +
            "Доля успешных прогонов показывает вероятность достижения или превышения плановой выручки.");
        Ready();
    }

    void Calculate()
    {
        if (busy) return;
        double[] v = new double[4];
        string[] bounds = { "от 1 до 100 000 чел./день", "от 0,01 до 1 000 000 ₽", "от 0 до 1 000 000 000 000 000 ₽", "целое число от 2 до 100 000" };
        double[] min = { 1, .01, 0, 2 }, max = { 100000, 1e6, 1e15, 100000 };
        for (int i = 0; i < 4; i++)
        {
            string raw = fields[i].Text.Trim().Replace(" ", "").Replace("\u00a0", "").Replace(',', '.');
            if (!double.TryParse(raw, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out v[i]) || v[i] < min[i] || v[i] > max[i] || (i == 3 && v[i] != Math.Truncate(v[i])))
            {
                notice.ForeColor = Color.DarkRed; notice.Text = "⚠ Ошибка ввода. " + fields[i].AccessibleName + ": укажите " + bounds[i] + ".";
                fields[i].Focus(); fields[i].SelectAll(); return;
            }
        }
        saved = fields.Select(x => x.Text).ToArray(); target = v[2]; busy = true;
        notice.ForeColor = Color.Black; notice.Text = "Выполняется моделирование…"; page.Enabled = false;
        var worker = new System.ComponentModel.BackgroundWorker();
        worker.DoWork += delegate (object sender, System.ComponentModel.DoWorkEventArgs e) { e.Result = new Forecast(v[0], v[1], v[2], (int)v[3], random); };
        worker.RunWorkerCompleted += delegate (object sender, System.ComponentModel.RunWorkerCompletedEventArgs e) {
            worker.Dispose(); if (IsDisposed || Disposing) return; busy = false; page.Enabled = true;
            if (e.Error != null) { notice.Text = "Ошибка расчёта. Проверьте параметры и повторите попытку."; return; }
            result = (Forecast)e.Result; Results();
        }; worker.RunWorkerAsync();
    }

    static string N(double x) { return x.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("ru-RU")); }

    void ShowHelp()
    {
        using (var dlg = new Form())
        {
            dlg.Text = "Справка о программе";
            dlg.BackColor = Color.White;
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.MinimizeBox = false; dlg.MaximizeBox = false;
            dlg.ShowInTaskbar = false;
            try { dlg.Icon = new Icon(Asset("Revenue.ico")); } catch { }
            int W = 470, H = 350;
            dlg.ClientSize = new Size(W, H);
            var title = new Label
            {
                Text = "Прогноз выручки — Метод Монте-Карло",
                AutoSize = false, Dock = DockStyle.Top, Height = 46, TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Times New Roman", 13f, FontStyle.Bold),
                ForeColor = Color.FromArgb(15, 90, 60), BackColor = Color.FromArgb(235, 250, 242)
            };
            var body = new Label
            {
                Text =
                    "Программа разработана студентами группы 23_ИП-491кв\n" +
                    "\n" +
                    "Разработал интерфейс — Мещеряков Никита\n" +
                    "Построил математическую модель — Крупин Степан\n" +
                    "Разработал программу — Ахмедов Тимур",
                AutoSize = false, Dock = DockStyle.Fill,
                Font = new Font("Times New Roman", 12f),
                ForeColor = Color.FromArgb(22, 48, 37),
                Padding = new Padding(24, 12, 24, 6),
                TextAlign = ContentAlignment.TopCenter
            };
            var footer = new Label
            {
                Text = "Моделирование месячной выручки: один товар, 30 дней, случайный поток покупателей (нормальное распределение, Box–Muller).",
                AutoSize = false, Dock = DockStyle.Bottom, Height = 54,
                Font = new Font("Times New Roman", 9.5f),
                ForeColor = Color.FromArgb(90, 110, 100),
                TextAlign = ContentAlignment.TopCenter,
                Padding = new Padding(18, 6, 18, 4)
            };
            var close = new RoundButton
            {
                Text = "Закрыть", Width = 170, Height = 40, Dock = DockStyle.Bottom,
                FlatStyle = FlatStyle.Flat, BackColor = Color.MediumSpringGreen, Cursor = Cursors.Hand
            };
            close.FlatAppearance.MouseOverBackColor = Color.FromArgb(0, 227, 140);
            close.Click += delegate { dlg.DialogResult = DialogResult.OK; };
            dlg.Controls.Add(body); dlg.Controls.Add(footer); dlg.Controls.Add(close); dlg.Controls.Add(title);
            dlg.AcceptButton = close; dlg.CancelButton = close;
            dlg.ShowDialog(this);
        }
    }

    void Results()
    {
        Reset("Результаты"); AcceptButton = null;
        Line("Результаты моделирования", "head");
        Line(saved[3] + " прогонов   ·   30 дней   ·   Цена " + saved[1] + " ₽", "section");
        Line("Средняя месячная выручка по итогам прогонов     " + N(result.Mean) + " ₽", "section");
        Line("Доля успешных прогонов     " + N(result.Success) + " %");
        double difference = result.Mean - target;
        double pct = target > 0 ? 100.0 * difference / target : 0;
        Line("Разница между средней и плановой выручкой     " + (difference >= 0.005 ? "+" : "") + N(difference) + " ₽   (" + (pct >= 0 ? "+" : "") + N(pct) + " %)");

        var histo = new HistogramView
        {
            Counts = result.Histogram,
            Lo = result.Min,
            Hi = result.Max,
            Marker = target,
            Margin = new Padding(0, Px(6), 0, Px(6))
        };
        page.Controls.Add(histo);

        Line("Медиана     " + N(result.Median) + " ₽        Интерквартильный размах (25%–75%)     " + N(result.P25) + " … " + N(result.P75) + " ₽");

        string weekly = "";
        for (int wI = 0; wI < result.WeeklyTotals.Length; wI++)
        {
            int days = Math.Min(7, Forecast.Days - wI * 7);
            weekly += (wI == 0 ? "" : "   |   ") + (days == 7 ? "Неделя " + (wI + 1) : "Дни " + (wI * 7 + 1) + "–" + Forecast.Days) + ": " + N(result.WeeklyTotals[wI]) + " ₽";
        }

        double riskP = 100.0 - result.Success;
        string verdict = difference >= 0
            ? "План достигается в среднем с запасом. Риск невыполнения оценивается как умеренный, если доля успешных прогонов выше 80 %."
            : "Средняя выручка ниже плановой. Рекомендуется увеличить поток покупателей, цену или пересмотреть плановый ориентир.";
        string conclusion =
            $"• Ожидаемый диапазон выручки: от {N(result.Min)} ₽ до {N(result.Max)} ₽.\n" +
            $"• Медианная выручка: {N(result.Median)} ₽; стандартное отклонение: {N(result.StdDev)} ₽.\n" +
            $"• Вероятность выполнения плана ({N(target)} ₽): {N(result.Success)} %. Вероятность невыполнения: {N(riskP)} %.\n" +
            $"• «Устойчивый минимум» (квартиль 25 %): не ниже {N(result.P25)} ₽ в {N(25)} % сценариев.\n" +
            $"• {verdict}";

        Card("Выводы и интерпретация", conclusion, Color.FromArgb(120, 210, 170));
        Card("Динамика по неделям (средние значения)", weekly);
        Card("Экстремумы моделирования",
            $"• Лучший прогон: {N(result.BestRunTotal)} ₽; худший прогон: {N(result.WorstRunTotal)} ₽.\n" +
            $"• Максимальный дневной спрос за все прогоны: {N(result.BestDayAvg)} ₽ (день {result.BestRunDay}).\n" +
            $"• Минимальный дневной спрос за все прогоны: {N(result.WorstDayAvg)} ₽ (день {result.WorstRunDay}).");
        Card("Детали расчёта",
            $"Средний поток: {saved[0]} чел./день; цена: {saved[1]} ₽; горизонт: 30 дней; число прогонов: {saved[3]}.\n" +
            $"Средняя дневная выручка: {N(result.Mean / Forecast.Days)} ₽.\n" +
            $"Ширина корзины гистограммы: {N(result.BucketWidth)} ₽; корзин: {result.Histogram.Length}.\n" +
            $"Разброс потока задан стандартным отклонением {Forecast.Spread} чел./день.");

        ActionButton("Изменить параметры", Inputs, true);
        var helpBack = new RoundButton
        {
            Text = "ℹ  Справка",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(225, 245, 235),
            ForeColor = Color.FromArgb(15, 90, 60),
            Cursor = Cursors.Hand
        };
        helpBack.FlatAppearance.MouseOverBackColor = Color.FromArgb(190, 235, 210);
        helpBack.Click += delegate { ShowHelp(); };
        page.Controls.Add(helpBack);
        Ready();
    }
}