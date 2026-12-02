using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace LastPickChecker
{
    /// <summary>
    /// Окно чекера. 02.12.2026 — новый вид: тёмная тема в цветах LastPick, свои кнопки/карточки (Ui.cs),
    /// согласие игрока перед стартом, этапы проверки со статусами, итог с плитками-фильтрами и поиском.
    /// Вся раскладка — в пикселях × масштаб экрана (_s), поэтому на 125–150 % ничего не наезжает.
    /// </summary>
    public class MainForm : Form
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        private readonly float _s;
        private readonly bool _isAdmin;
        private readonly List<string> _checkNames = new List<string>();

        private HeaderBar _header;
        private Panel _start, _run, _done;

        // экран 1
        private Card _intro, _side;
        private Label _introTitle, _introLead, _sideTitle, _adminNote, _goNote;
        private InfoList _features, _howTo;
        private DarkCheck _consent;
        private FlatButton _go;

        // экран 2
        private Label _runTitle, _runStep, _runPct, _stepsCap, _logCap;
        private ProgressLine _bar;
        private Card _stepsCard, _logCard;
        private ListBox _steps, _log;
        private int _curStep = -1;

        // экран 3
        private Card _verdictCard, _searchBox, _detailBox;
        private Label _verdict, _verdictSub, _verdictMeta, _shown;
        private KpiTile[] _tiles;
        private TextBox _search, _detail;
        private DarkCheck _onlyImportant;
        private DarkList _list;
        private FlatButton _openReport, _openFolder, _close;
        private Sev? _tileFilter;

        private Session _session;

        public MainForm()
        {
            _isAdmin = Util.IsAdmin();
            using (Graphics g = CreateGraphics()) _s = Math.Max(1f, g.DpiX / 96f);
            foreach (ICheck c in App.All()) _checkNames.Add(c.Name);

            Text = "LastPick — проверка ПК " + App.Version;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Theme.Bg;
            ForeColor = Theme.Fg;
            // На ноутбуке 1366×768 рабочая область ~728 px: окно не должно уходить кнопками под панель задач.
            Rectangle work = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min(S(1120), work.Width - S(20)), Math.Min(S(740), work.Height - S(48)));
            MinimumSize = new Size(Math.Min(S(960), work.Width), Math.Min(S(640), work.Height));
            DoubleBuffered = true;

            _header = new HeaderBar();
            _header.IsAdmin = _isAdmin;
            _header.Version = App.Version;
            Controls.Add(_header);

            BuildStart();
            BuildRun();
            BuildDone();
            Controls.Add(_start);
            Controls.Add(_run);
            Controls.Add(_done);
            ShowScreen(_start);
            DoLayout();
        }

        private int S(float v) { return (int)Math.Round(v * _s); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Тёмный заголовок окна (Windows 10 1809+ / 11). Старые системы просто игнорируют.
            try
            {
                int on = 1;
                if (Native.DwmSetWindowAttribute(Handle, 20, ref on, 4) != 0)
                    Native.DwmSetWindowAttribute(Handle, 19, ref on, 4);
            }
            catch { }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_start != null) DoLayout();
        }

        private void ShowScreen(Panel p)
        {
            _start.Visible = p == _start;
            _run.Visible = p == _run;
            _done.Visible = p == _done;
        }

        // ══════════════════════════════════════════════════════════
        //  Экран 1 — старт
        // ══════════════════════════════════════════════════════════

        private void BuildStart()
        {
            _start = Screen();

            _intro = new Card();
            _start.Controls.Add(_intro);

            _introTitle = MakeLabel("Проверка компьютера на читы", 19f, Theme.Fg, true);
            _intro.Controls.Add(_introTitle);

            _introLead = MakeLabel(
                "Программа читает следы работы Windows и игры: что запускалось, что удаляли, какие моды стоят " +
                "и что сейчас в памяти Minecraft. Результат сразу видно в этом окне — модератор LastPick смотрит его " +
                "через демонстрацию экрана.\r\n\r\nНичего не меняется в системе. Документы, переписки и пароли не читаются. " +
                "Отчёт сохраняется на диск, только если нажать кнопку.", 10f, Theme.Dim, false);
            _intro.Controls.Add(_introLead);

            _features = new InfoList();
            _features.Columns = 2;
            _features.Style = InfoList.Kind.Icon;
            _features.Add("Моды и версии Minecraft", "манифесты модов, пакеты чит-клиентов, их папки и конфиги");
            _features.Add("Память запущенной игры", "чит, вколотый в игру без файла, тоже виден");
            _features.Add("Удалённые файлы", "журнал NTFS за 60 дней и корзина");
            _features.Add("Что запускалось", "Prefetch, BAM, UserAssist, Shimcache");
            _features.Add("Процессы и драйверы", "подписи, DLL и агенты внутри Java");
            _features.Add("Следы зачистки", "очищенные журналы, чистильщики");
            _intro.Controls.Add(_features);

            _consent = new DarkCheck();
            _consent.Font = new Font("Segoe UI", 9.5f);
            _consent.Text = "Я согласен на проверку: программа прочитает историю запуска программ, список файлов и процессов " +
                            "этого компьютера. Отчёт остаётся на этом ПК и никуда не отправляется.";
            _consent.CheckedChanged += delegate { _go.Enabled = _consent.Checked; };
            _intro.Controls.Add(_consent);

            _go = new FlatButton();
            _go.Primary = true;
            _go.Text = "Начать проверку";
            _go.Font = new Font("Segoe UI Semibold", 11f);
            _go.Enabled = false;
            _go.Click += delegate { if (_consent.Checked) StartRun(); };
            _intro.Controls.Add(_go);

            _goNote = MakeLabel("Занимает 1–5 минут. Не выключайте компьютер и не закрывайте окно.", 9f, Theme.Faint, false);
            _intro.Controls.Add(_goNote);

            _side = new Card();
            _side.Fill = Theme.Surface;
            _start.Controls.Add(_side);

            _sideTitle = MakeLabel("Перед началом", 13f, Theme.Fg, true);
            _side.Controls.Add(_sideTitle);

            _howTo = new InfoList();
            _howTo.Style = InfoList.Kind.Number;
            _howTo.Add("Запустите Minecraft", "Тем лаунчером и с теми модами, с которыми играете на турнире. Самые хитрые читы видно только в памяти работающей игры.");
            _howTo.Add("Включите демонстрацию экрана", "Модератор смотрит результат вместе с вами.");
            _howTo.Add("Не закрывайте игру и это окно", "До конца проверки. Компьютер может немного подтормаживать.");
            _side.Controls.Add(_howTo);

            _adminNote = MakeLabel(_isAdmin
                    ? "✔  Запущено от имени администратора — доступны все проверки."
                    : "⚠  Нет прав администратора: удалённые файлы, Prefetch, BAM и журналы Windows будут пропущены. " +
                      "Закройте программу и запустите её правой кнопкой → «Запуск от имени администратора».",
                9.5f, _isAdmin ? Theme.Ok : Theme.Level(Sev.High), false);
            _side.Controls.Add(_adminNote);
        }

        // ══════════════════════════════════════════════════════════
        //  Экран 2 — идёт проверка
        // ══════════════════════════════════════════════════════════

        private void BuildRun()
        {
            _run = Screen();

            _runTitle = MakeLabel("Идёт проверка…", 19f, Theme.Fg, true);
            _run.Controls.Add(_runTitle);
            _runStep = MakeLabel("Подготовка", 10f, Theme.Dim, false);
            _run.Controls.Add(_runStep);
            _runPct = MakeLabel("0 %", 22f, Theme.Accent2, true);
            _runPct.TextAlign = ContentAlignment.MiddleRight;
            _run.Controls.Add(_runPct);

            _bar = new ProgressLine();
            _run.Controls.Add(_bar);

            _stepsCard = new Card();
            _run.Controls.Add(_stepsCard);
            _stepsCap = MakeLabel("ЭТАПЫ", 8.5f, Theme.Faint, true);
            _stepsCard.Controls.Add(_stepsCap);
            _steps = new ListBox();
            _steps.BorderStyle = BorderStyle.None;
            _steps.BackColor = Theme.Surface;
            _steps.ForeColor = Theme.Fg;
            _steps.DrawMode = DrawMode.OwnerDrawFixed;
            _steps.ItemHeight = S(30);
            _steps.IntegralHeight = false;
            _steps.SelectionMode = SelectionMode.None;
            _steps.DrawItem += DrawStep;
            foreach (string n in _checkNames) _steps.Items.Add(new StepItem(n));
            _steps.HandleCreated += delegate { Theme.DarkScrollbars(_steps); };
            _stepsCard.Controls.Add(_steps);

            _logCard = new Card();
            _run.Controls.Add(_logCard);
            _logCap = MakeLabel("ЖУРНАЛ", 8.5f, Theme.Faint, true);
            _logCard.Controls.Add(_logCap);
            _log = new ListBox();
            _log.BorderStyle = BorderStyle.None;
            _log.BackColor = Theme.Surface;
            _log.ForeColor = Theme.Dim;
            _log.Font = new Font("Consolas", 9f);
            _log.IntegralHeight = false;
            _log.HorizontalScrollbar = true;
            _log.HandleCreated += delegate { Theme.DarkScrollbars(_log); };
            _logCard.Controls.Add(_log);
        }

        private class StepItem
        {
            public string Name;
            public int State;        // 0 ждёт, 1 идёт, 2 готово, 3 пропущено, 4 ошибка
            public Sev Worst;
            public int Notable;      // находок от «подозрительно» и выше
            public StepItem(string n) { Name = n; }
            public override string ToString() { return Name; }
        }

        private void DrawStep(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            StepItem it = (StepItem)_steps.Items[e.Index];
            Graphics g = e.Graphics;
            Rectangle r = e.Bounds;
            using (SolidBrush bg = new SolidBrush(it.State == 1 ? Theme.Surface2 : Theme.Surface)) g.FillRectangle(bg, r);
            Theme.Smooth(g);

            float d = S(14);
            RectangleF ic = new RectangleF(r.X + S(10), r.Y + (r.Height - d) / 2f, d, d);
            switch (it.State)
            {
                case 1:
                    using (Pen p = new Pen(Theme.Accent, S(2))) g.DrawEllipse(p, ic);
                    using (SolidBrush b = new SolidBrush(Theme.Accent2)) g.FillEllipse(b, ic.X + d * 0.3f, ic.Y + d * 0.3f, d * 0.4f, d * 0.4f);
                    break;
                case 2:
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(40, Theme.Ok))) g.FillEllipse(b, ic);
                    using (Pen p = new Pen(Theme.Ok, S(2)))
                    {
                        p.StartCap = System.Drawing.Drawing2D.LineCap.Round; p.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                        g.DrawLines(p, new PointF[] {
                            new PointF(ic.X + d * 0.27f, ic.Y + d * 0.52f),
                            new PointF(ic.X + d * 0.45f, ic.Y + d * 0.70f),
                            new PointF(ic.X + d * 0.75f, ic.Y + d * 0.33f) });
                    }
                    break;
                case 3:
                    using (Pen p = new Pen(Theme.Faint, S(1.5f))) { g.DrawEllipse(p, ic); g.DrawLine(p, ic.X + d * 0.3f, ic.Y + d / 2, ic.Right - d * 0.3f, ic.Y + d / 2); }
                    break;
                case 4:
                    using (SolidBrush b = new SolidBrush(Theme.Level(Sev.Critical))) g.FillEllipse(b, ic);
                    break;
                default:
                    using (Pen p = new Pen(Theme.Line, S(1.5f))) g.DrawEllipse(p, ic);
                    break;
            }

            Color fg = it.State == 0 ? Theme.Faint : (it.State == 1 ? Theme.Fg : Theme.Dim);
            Rectangle tr = new Rectangle(r.X + S(34), r.Y, r.Width - S(34) - S(96), r.Height);
            TextRenderer.DrawText(g, it.Name, _steps.Font, tr, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.Left);

            string tail = it.State == 3 ? "нет прав" : (it.State == 4 ? "ошибка" : (it.State == 2 && it.Notable > 0 ? it.Notable + " " + Plural(it.Notable, "запись", "записи", "записей") : ""));
            if (tail.Length > 0)
            {
                Color tc = it.State == 2 ? Theme.Level(it.Worst) : Theme.Faint;
                using (Font f = new Font("Segoe UI Semibold", 8.5f))
                {
                    Size ts = TextRenderer.MeasureText(tail, f);
                    RectangleF pill = new RectangleF(r.Right - ts.Width - S(22), r.Y + (r.Height - S(20)) / 2f, ts.Width + S(12), S(20));
                    using (System.Drawing.Drawing2D.GraphicsPath p = Theme.Round(pill, S(10)))
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(30, tc))) g.FillPath(b, p);
                    TextRenderer.DrawText(g, tail, f, Rectangle.Round(pill), tc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }
        }

        // ══════════════════════════════════════════════════════════
        //  Экран 3 — результат
        // ══════════════════════════════════════════════════════════

        private void BuildDone()
        {
            _done = Screen();

            _verdictCard = new Card();
            _done.Controls.Add(_verdictCard);
            _verdict = MakeLabel("Проверка завершена", 17f, Theme.Fg, true);
            _verdictCard.Controls.Add(_verdict);
            _verdictSub = MakeLabel("", 9.5f, Theme.Dim, false);
            _verdictCard.Controls.Add(_verdictSub);
            _verdictMeta = MakeLabel("", 9f, Theme.Faint, false);
            _verdictMeta.TextAlign = ContentAlignment.TopRight;
            _verdictCard.Controls.Add(_verdictMeta);

            Sev[] levels = { Sev.Critical, Sev.High, Sev.Medium, Sev.Low, Sev.Info };
            _tiles = new KpiTile[levels.Length];
            for (int i = 0; i < levels.Length; i++)
            {
                KpiTile t = new KpiTile();
                t.Level = levels[i];
                t.Caption = Report.SevName(levels[i]);
                t.Click += delegate (object s, EventArgs e)
                {
                    KpiTile k = (KpiTile)s;
                    _tileFilter = _tileFilter.HasValue && _tileFilter.Value == k.Level ? (Sev?)null : k.Level;
                    foreach (KpiTile x in _tiles) { x.Selected = _tileFilter.HasValue && x.Level == _tileFilter.Value; x.Invalidate(); }
                    FillList();
                };
                _tiles[i] = t;
                _done.Controls.Add(t);
            }

            _searchBox = new Card();
            _searchBox.Fill = Theme.Surface2;
            _searchBox.Radius = 8;
            _done.Controls.Add(_searchBox);
            _search = new TextBox();
            _search.BorderStyle = BorderStyle.None;
            _search.BackColor = Theme.Surface2;
            _search.ForeColor = Theme.Fg;
            _search.Font = new Font("Segoe UI", 10f);
            _search.TextChanged += delegate { FillList(); };
            _search.HandleCreated += delegate { try { SendMessage(_search.Handle, 0x1501, new IntPtr(1), "Поиск по находкам: путь, имя файла, мод…"); } catch { } };
            _searchBox.Controls.Add(_search);

            _onlyImportant = new DarkCheck();
            _onlyImportant.Text = "Только прямые улики (снимите — покажет всё собранное)";
            _onlyImportant.ForeColor = Theme.Dim;
            _onlyImportant.Checked = true;
            _onlyImportant.CheckedChanged += delegate { FillList(); };
            _done.Controls.Add(_onlyImportant);

            _shown = MakeLabel("", 9f, Theme.Faint, false);
            _shown.TextAlign = ContentAlignment.MiddleRight;
            _done.Controls.Add(_shown);

            _list = new DarkList(S(32));
            _list.Columns.Add("Уровень", S(130));
            _list.Columns.Add("Проверка", S(230));
            _list.Columns.Add("Что найдено", S(470));
            _list.Columns.Add("Когда", S(140));
            _list.SelectedIndexChanged += delegate { ShowDetail(); };
            _list.DoubleClick += delegate { OpenLocation(); };
            _list.MouseDown += delegate (object s, MouseEventArgs e)
            {
                ListViewItem hit = _list.GetItemAt(e.X, e.Y);
                if (hit != null) hit.Selected = true;
            };
            _list.Resize += delegate { FitLastColumn(); };

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = new ToolStripProfessionalRenderer(new DarkColors());
            menu.BackColor = Theme.Surface2;
            menu.ForeColor = Theme.Fg;
            ToolStripMenuItem miOpen = new ToolStripMenuItem("Открыть расположение файла");
            miOpen.Click += delegate { OpenLocation(); };
            ToolStripMenuItem miCopy = new ToolStripMenuItem("Скопировать путь");
            miCopy.Click += delegate
            {
                string p = PathOfSelected();
                if (p.Length > 0) { try { Clipboard.SetText(p); } catch { } }
            };
            ToolStripMenuItem miCopyAll = new ToolStripMenuItem("Скопировать всю находку");
            miCopyAll.Click += delegate { try { if (_detail.Text.Length > 0) Clipboard.SetText(_detail.Text); } catch { } };
            foreach (ToolStripMenuItem mi in new ToolStripMenuItem[] { miOpen, miCopy, miCopyAll }) { mi.ForeColor = Theme.Fg; menu.Items.Add(mi); }
            _list.ContextMenuStrip = menu;
            _done.Controls.Add(_list);

            _detailBox = new Card();
            _detailBox.Fill = Theme.Surface;
            _detailBox.Radius = 10;
            _done.Controls.Add(_detailBox);
            _detail = new TextBox();
            _detail.Multiline = true;
            _detail.ReadOnly = true;
            _detail.ScrollBars = ScrollBars.Vertical;
            _detail.BorderStyle = BorderStyle.None;
            _detail.BackColor = Theme.Surface;
            _detail.ForeColor = Theme.Dim;
            _detail.Font = new Font("Consolas", 9.5f);
            _detail.HandleCreated += delegate { Theme.DarkScrollbars(_detail); };
            _detailBox.Controls.Add(_detail);

            _openReport = new FlatButton();
            _openReport.Primary = true;
            _openReport.Text = "Сохранить и открыть отчёт";
            _openReport.Font = new Font("Segoe UI Semibold", 10f);
            _openReport.Click += delegate
            {
                try
                {
                    App.OpenPath(Report.WriteHtml(_session));
                    Report.WriteJson(_session);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Не удалось создать отчёт:\r\n" + ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            _done.Controls.Add(_openReport);

            _openFolder = new FlatButton();
            _openFolder.Text = "Папка с отчётом";
            _openFolder.Font = new Font("Segoe UI Semibold", 10f);
            _openFolder.Click += delegate { if (_session != null) App.OpenPath(_session.OutDir); };
            _done.Controls.Add(_openFolder);

            _close = new FlatButton();
            _close.Text = "Закрыть";
            _close.Font = new Font("Segoe UI Semibold", 10f);
            _close.Click += delegate { Close(); };
            _done.Controls.Add(_close);
        }

        private void FitLastColumn()
        {
            if (_list.Columns.Count < 4) return;
            // «Что найдено» забирает всё, кроме места под время; саму «Когда» ListView растягивает до края
            // (-2 = LVSCW_AUTOSIZE_USEHEADER у последней колонки): без горизонтальной прокрутки и без белой
            // щели заголовка справа.
            int used = _list.Columns[0].Width + _list.Columns[1].Width + S(150);
            int w = _list.ClientSize.Width - used;
            if (w > S(200)) _list.Columns[2].Width = w;
            _list.Columns[3].Width = -2;
        }

        private void FillList()
        {
            if (_session == null) return;
            string q = _search.Text.Trim().ToLowerInvariant();

            List<KeyValuePair<CheckResult, Finding>> all = new List<KeyValuePair<CheckResult, Finding>>();
            int total = 0;
            foreach (CheckResult r in _session.Results)
                foreach (Finding f in r.Findings) { all.Add(new KeyValuePair<CheckResult, Finding>(r, f)); total++; }
            all.Sort(delegate (KeyValuePair<CheckResult, Finding> a, KeyValuePair<CheckResult, Finding> b)
            {
                return b.Value.Level.CompareTo(a.Value.Level);
            });

            _list.BeginUpdate();
            _list.Items.Clear();
            Sev min = _onlyImportant.Checked ? Sev.High : Sev.Info;
            foreach (KeyValuePair<CheckResult, Finding> kv in all)
            {
                Finding f = kv.Value;
                if (_tileFilter.HasValue) { if (f.Level != _tileFilter.Value) continue; }
                else if (f.Level < min) continue;
                if (q.Length > 0 && f.Title.ToLowerInvariant().IndexOf(q, StringComparison.Ordinal) < 0 &&
                    f.Detail.ToLowerInvariant().IndexOf(q, StringComparison.Ordinal) < 0 &&
                    kv.Key.Name.ToLowerInvariant().IndexOf(q, StringComparison.Ordinal) < 0) continue;

                ListViewItem it = new ListViewItem(Report.SevName(f.Level));
                it.SubItems.Add(kv.Key.Name);
                it.SubItems.Add(f.Title);
                it.SubItems.Add(f.When.HasValue && f.When.Value != DateTime.MinValue ? Util.Time(f.When.Value) : "");
                it.Tag = f;
                _list.Items.Add(it);
            }
            _list.EndUpdate();
            FitLastColumnLater();

            _shown.Text = "Показано " + _list.Items.Count + " из " + total;
            _onlyImportant.Enabled = !_tileFilter.HasValue;

            if (_list.Items.Count > 0) _list.Items[0].Selected = true;
            else _detail.Text = q.Length > 0
                ? "По запросу «" + _search.Text.Trim() + "» ничего не нашлось."
                : (_onlyImportant.Checked && !_tileFilter.HasValue
                    ? "Прямых улик не найдено — совпадений с базой читов нет.\r\nСнимите галочку, чтобы посмотреть всё собранное."
                    : "Записей нет.");
        }

        /// <summary>Достаёт путь из деталей находки: строка «Путь:» или «Полный путь:».</summary>
        private string PathOfSelected()
        {
            if (_list.SelectedItems.Count == 0) return "";
            Finding f = _list.SelectedItems[0].Tag as Finding;
            if (f == null) return "";

            foreach (string raw in f.Detail.Split(new string[] { "\r\n" }, StringSplitOptions.None))
            {
                string line = raw.Trim();
                foreach (string pfx in new string[] { "Полный путь: ", "Путь: ", "Файл: ", "Исходный путь: " })
                {
                    if (!line.StartsWith(pfx, StringComparison.Ordinal)) continue;
                    string p = line.Substring(pfx.Length).Trim();
                    if (p.Length > 2 && p[1] == ':') return p;
                }
            }
            return "";
        }

        private void OpenLocation()
        {
            string p = PathOfSelected();
            if (p.Length == 0)
            {
                MessageBox.Show(this, "У этой находки нет пути к файлу — она собрана из реестра, журнала или памяти.",
                    "Нет файла", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                if (File.Exists(p) || Directory.Exists(p))
                {
                    System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + p + "\"");
                    return;
                }
                string dir = Path.GetDirectoryName(p);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
                    MessageBox.Show(this, "Самого файла на диске уже нет — открыта папка, где он лежал:\r\n" + dir,
                        "Файл удалён", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                else
                    MessageBox.Show(this, "Ни файла, ни его папки на диске нет:\r\n" + p,
                        "Файл удалён", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось открыть:\r\n" + ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ShowDetail()
        {
            if (_list.SelectedItems.Count == 0) return;
            Finding f = _list.SelectedItems[0].Tag as Finding;
            if (f == null) return;
            _detail.Text = Report.SevName(f.Level).ToUpperInvariant() + "  ·  " + f.Title +
                (f.When.HasValue && f.When.Value != DateTime.MinValue ? "\r\nВремя: " + Util.Time(f.When.Value) : "") +
                "\r\n\r\n" + f.Detail;
        }

        // ══════════════════════════════════════════════════════════
        //  Раскладка
        // ══════════════════════════════════════════════════════════

        private void DoLayout()
        {
            int W = ClientSize.Width, H = ClientSize.Height;
            int head = S(60), M = S(28);
            _header.SetBounds(0, 0, W, head);
            foreach (Panel p in new Panel[] { _start, _run, _done }) p.SetBounds(0, head, W, H - head);
            int ph = H - head;

            // ── старт ──
            int sideW = S(370);
            int introW = W - M * 3 - sideW;
            _intro.SetBounds(M, M, introW, ph - M * 2);
            _side.SetBounds(M * 2 + introW, M, sideW, ph - M * 2);

            int ix = S(30), iw = introW - ix * 2, y = S(28);
            _introTitle.SetBounds(ix, y, iw, S(40)); y += S(48);
            _introLead.SetBounds(ix, y, iw, HeightOf(_introLead, iw)); y += _introLead.Height + S(22);
            _features.SetBounds(ix, y, iw, _features.PreferredHeight(iw, this)); y += _features.Height + S(20);
            int goH = S(48);
            int bottom = _intro.Height - S(28);
            _goNote.SetBounds(ix, bottom - S(20), iw, S(22));
            _go.SetBounds(ix, bottom - S(20) - S(12) - goH, S(250), goH);
            int consentH = HeightOf(_consent, iw - S(28)) + S(4);
            _consent.SetBounds(ix, _go.Top - S(18) - consentH, iw, consentH);
            // Низкий экран: список «что смотрим» прячем, чтобы не налез на согласие и кнопку
            _features.Visible = _features.Bottom <= _consent.Top - S(12);

            int sx = S(26), sw = sideW - sx * 2;
            _sideTitle.SetBounds(sx, S(26), sw, S(30));
            _howTo.SetBounds(sx, S(70), sw, _howTo.PreferredHeight(sw, this));
            int an = HeightOf(_adminNote, sw);
            _adminNote.SetBounds(sx, _side.Height - S(26) - an, sw, an);

            // ── проверка ──
            _runTitle.SetBounds(M, M, W - M * 2 - S(200), S(40));
            _runPct.SetBounds(W - M - S(200), M - S(4), S(200), S(48));
            _runStep.SetBounds(M, M + S(44), W - M * 2, S(24));
            _bar.SetBounds(M, M + S(80), W - M * 2, S(10));
            int cardsTop = M + S(112);
            int stepsW = S(450);
            _stepsCard.SetBounds(M, cardsTop, stepsW, ph - cardsTop - M);
            _logCard.SetBounds(M * 2 + stepsW - S(8), cardsTop, W - M * 3 - stepsW + S(8), ph - cardsTop - M);
            _stepsCap.SetBounds(S(18), S(14), S(200), S(20));
            _steps.SetBounds(S(10), S(40), _stepsCard.Width - S(20), _stepsCard.Height - S(52));
            _logCap.SetBounds(S(18), S(14), S(200), S(20));
            _log.SetBounds(S(16), S(40), _logCard.Width - S(28), _logCard.Height - S(52));

            // ── результат ──
            // Низкое окно (ноутбук) — плитки и детали компактнее, чтобы список находок не схлопнулся
            bool compact = ph < S(640);
            int vy = S(compact ? 12 : 18);
            _verdictCard.SetBounds(M, vy, W - M * 2, S(compact ? 76 : 84));
            _verdict.SetBounds(S(28), S(compact ? 8 : 12), _verdictCard.Width - S(56) - S(260), S(38));
            _verdictSub.SetBounds(S(30), S(compact ? 44 : 50), _verdictCard.Width - S(60) - S(260), S(24));
            _verdictMeta.SetBounds(_verdictCard.Width - S(28) - S(260), S(compact ? 10 : 16), S(260), S(52));

            int ty = _verdictCard.Bottom + S(compact ? 10 : 12), tileH = S(compact ? 56 : 66), gap = S(12);
            int tileW = (W - M * 2 - gap * (_tiles.Length - 1)) / _tiles.Length;
            for (int i = 0; i < _tiles.Length; i++) _tiles[i].SetBounds(M + i * (tileW + gap), ty, tileW, tileH);

            int by = ty + tileH + S(compact ? 10 : 14);
            int sbW = S(compact ? 300 : 360), sbH = S(36);
            _searchBox.SetBounds(M, by, sbW, sbH);
            _search.SetBounds(S(12), (sbH - _search.PreferredHeight) / 2, sbW - S(24), _search.PreferredHeight);
            _shown.SetBounds(W - M - S(170), by, S(170), sbH);
            _onlyImportant.Text = compact || W < S(1080) ? "Только прямые улики" : "Только прямые улики (снимите — покажет всё собранное)";
            _onlyImportant.SetBounds(M + sbW + S(20), by + S(7), _shown.Left - (M + sbW + S(20)) - S(10), S(26));

            int btnH = S(compact ? 38 : 42);
            int btnY = ph - S(compact ? 14 : 20) - btnH;
            _openReport.SetBounds(M, btnY, S(250), btnH);
            _openFolder.SetBounds(M + S(262), btnY, S(190), btnH);
            _close.SetBounds(M + S(464), btnY, S(130), btnH);

            int detailH = S(compact ? 92 : 128);
            _detailBox.SetBounds(M, btnY - S(compact ? 10 : 14) - detailH, W - M * 2, detailH);
            _detail.SetBounds(S(14), S(10), _detailBox.Width - S(20), detailH - S(20));

            int listTop = by + sbH + S(compact ? 8 : 12);
            _list.SetBounds(M, listTop, W - M * 2, _detailBox.Top - S(compact ? 8 : 12) - listTop);
            FitLastColumnLater();
        }

        /// <summary>
        /// Подогнать колонку ещё раз, когда ListView решит, нужна ли ему вертикальная прокрутка: при первом
        /// проходе её ещё нет, колонка встаёт на всю ширину — и снизу вылезает горизонтальная прокрутка.
        /// </summary>
        private void FitLastColumnLater()
        {
            FitLastColumn();
            if (IsHandleCreated) BeginInvoke(new Action(FitLastColumn));
        }

        private static int HeightOf(Control c, int width)
        {
            Size sz = TextRenderer.MeasureText(c.Text, c.Font, new Size(width, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            return sz.Height + 2;
        }

        // ══════════════════════════════════════════════════════════
        //  Запуск
        // ══════════════════════════════════════════════════════════

        private void StartRun()
        {
            _session = new Session();
            _session.IsAdmin = _isAdmin;
            _session.Nick = Environment.UserName;
            _session.Code = "";
            _session.Started = DateTime.Now;

            try { _session.OutDir = App.MakeOutDir(_session.Nick); }
            catch (Exception e)
            {
                MessageBox.Show(this, "Не удалось создать папку для отчёта:\r\n" + e.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            ShowScreen(_run);
            _bar.Value = 0;
            _curStep = -1;

            Thread t = new Thread(delegate ()
            {
                try
                {
                    App.RunAll(_session,
                        delegate (int i, int total, string name) { Progress(i, total, name); },
                        delegate (Action a) { Invoke(a); });
                    BeginInvoke(new Action(delegate { Finish(); }));
                }
                catch (Exception e)
                {
                    BeginInvoke(new Action(delegate
                    {
                        MessageBox.Show(this, "Проверка прервалась:\r\n" + e, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        ShowScreen(_start);
                    }));
                }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        private void Progress(int i, int total, string name)
        {
            try
            {
                BeginInvoke(new Action(delegate
                {
                    int idx = i - 1;
                    if (idx != _curStep)
                    {
                        if (_curStep >= 0) CloseStep(_curStep);
                        _curStep = idx;
                        if (idx >= 0 && idx < _steps.Items.Count)
                        {
                            ((StepItem)_steps.Items[idx]).State = 1;
                            _steps.TopIndex = Math.Max(0, idx - 4);
                        }
                    }
                    _steps.Invalidate();
                    _bar.Value = total > 0 ? (i - 1f) / total : 0;
                    _runPct.Text = (total > 0 ? (int)((i - 1) * 100f / total) : 0) + " %";
                    _runStep.Text = "Этап " + i + " из " + total + " · " + name;
                    _log.Items.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + name);
                    _log.TopIndex = Math.Max(0, _log.Items.Count - 1);
                }));
            }
            catch { }
        }

        private void CloseStep(int idx)
        {
            if (idx < 0 || idx >= _steps.Items.Count) return;
            StepItem it = (StepItem)_steps.Items[idx];
            it.State = 2;
            // Список результатов пополняет фоновый поток — читаем осторожно, этап к этому моменту уже закончен
            try
            {
                if (idx >= _session.Results.Count) return;
                CheckResult r = _session.Results[idx];
                it.State = r.Skipped ? 3 : (!string.IsNullOrEmpty(r.Error) ? 4 : 2);
                it.Worst = r.Worst();
                it.Notable = r.CountFrom(Sev.Medium);
            }
            catch { }
        }

        private void Finish()
        {
            if (_curStep >= 0) CloseStep(_curStep);
            _bar.Value = 1;
            _runPct.Text = "100 %";
            ShowResult(_session, DateTime.Now - _session.Started);
        }

        /// <summary>Показ итога (вызывается и из tools\Preview для скриншотов на тестовых данных).</summary>
        public void ShowResult(Session s, TimeSpan took)
        {
            _session = s;
            Sev worst = s.Worst();
            string title;
            switch (worst)
            {
                case Sev.Critical: title = "Найдены читы — совпадения с базой"; break;
                case Sev.High: title = "Есть прямые улики — нужен разбор"; break;
                case Sev.Medium: title = "Прямых улик нет, есть записи для просмотра"; break;
                default: title = "Явных признаков не найдено"; break;
            }
            Color color = worst >= Sev.Medium ? Theme.Level(worst) : Theme.Ok;
            _verdict.Text = title;
            _verdict.ForeColor = color;
            _verdictCard.AccentBar = color;
            _verdictCard.Invalidate();

            int direct = s.Count(Sev.Critical) + s.Count(Sev.High);
            _verdictSub.Text = "Прямых улик: " + direct + "   ·   фоновых записей: " + (s.Count(Sev.Medium) + s.Count(Sev.Low)) +
                (s.IsAdmin ? "" : "   ·   часть проверок пропущена (нет прав администратора)");
            _verdictMeta.Text = "Проверок: " + s.Results.Count + "\r\nЗаняло: " +
                ((int)took.TotalMinutes > 0 ? (int)took.TotalMinutes + " мин " : "") + took.Seconds + " с" +
                "\r\n" + Util.Time(s.Started);

            foreach (KpiTile t in _tiles) { t.Count = s.Count(t.Level); t.Selected = false; t.Invalidate(); }
            _tileFilter = null;
            FillList();
            ShowScreen(_done);
        }

        /// <summary>Для tools\Preview: показать экран проверки в заданном состоянии.</summary>
        public void ShowRunDemo(int doneSteps, string current)
        {
            ShowScreen(_run);
            for (int i = 0; i < _steps.Items.Count; i++)
            {
                StepItem it = (StepItem)_steps.Items[i];
                it.State = i < doneSteps ? 2 : (i == doneSteps ? 1 : 0);
                if (i == 2) { it.Worst = Sev.High; it.Notable = 3; }
                if (i == 5) { it.State = i < doneSteps ? 3 : it.State; }
            }
            _bar.Value = doneSteps / (float)_steps.Items.Count;
            _runPct.Text = (int)(doneSteps * 100f / _steps.Items.Count) + " %";
            _runStep.Text = "Этап " + (doneSteps + 1) + " из " + _steps.Items.Count + " · " + current;
            for (int i = 0; i < doneSteps + 1 && i < _checkNames.Count; i++) _log.Items.Add("00:00:" + (10 + i) + "  " + _checkNames[i]);
            _steps.Invalidate();
        }

        public void ConsentDemo() { _consent.Checked = true; }

        // ══════════════════════════════════════════════════════════
        //  Фабрики
        // ══════════════════════════════════════════════════════════

        private Panel Screen()
        {
            Panel p = new Panel();
            p.BackColor = Theme.Bg;
            return p;
        }

        private static Label MakeLabel(string text, float size, Color color, bool semibold)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = new Font(semibold ? "Segoe UI Semibold" : "Segoe UI", size);
            l.ForeColor = color;
            l.BackColor = Color.Transparent;
            l.AutoSize = false;
            l.UseMnemonic = false;
            return l;
        }

        private static string Plural(int n, string one, string few, string many)
        {
            int d = n % 10, c = n % 100;
            if (d == 1 && c != 11) return one;
            if (d >= 2 && d <= 4 && (c < 12 || c > 14)) return few;
            return many;
        }
    }

    /// <summary>Тёмное контекстное меню.</summary>
    internal class DarkColors : ProfessionalColorTable
    {
        public override Color MenuItemSelected { get { return Theme.Hover; } }
        public override Color MenuItemBorder { get { return Theme.Line; } }
        public override Color MenuBorder { get { return Theme.Line; } }
        public override Color ToolStripDropDownBackground { get { return Theme.Surface2; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Surface2; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Surface2; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Surface2; } }
        public override Color MenuItemSelectedGradientBegin { get { return Theme.Hover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Theme.Hover; } }
    }

    /// <summary>Список находок: сам рисует строки, плашку уровня и тёмный заголовок.</summary>
    public class DarkList : ListView
    {
        public DarkList(int rowHeight)
        {
            DoubleBuffered = true;
            OwnerDraw = true;
            View = View.Details;
            FullRowSelect = true;
            MultiSelect = false;
            HideSelection = false;
            BorderStyle = BorderStyle.None;
            BackColor = Theme.Surface;
            ForeColor = Theme.Fg;
            HeaderStyle = ColumnHeaderStyle.Nonclickable;
            ShowItemToolTips = true;
            ImageList il = new ImageList();
            il.ImageSize = new Size(1, rowHeight);   // единственный способ задать высоту строки
            SmallImageList = il;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkScrollbars(this);
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong32(IntPtr h, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        private static extern int SetWindowLong32(IntPtr h, int index, int value);

        /// <summary>
        /// Горизонтальная прокрутка не нужна: колонки подогнаны под ширину, длинный текст обрезается многоточием,
        /// а целиком он виден в панели подробностей. ListView же включает её от лишнего пикселя.
        /// </summary>
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x83 && IsHandleCreated)   // WM_NCCALCSIZE
            {
                const int GWL_STYLE = -16, WS_HSCROLL = 0x00100000;
                int style = GetWindowLong32(Handle, GWL_STYLE);
                if ((style & WS_HSCROLL) != 0) SetWindowLong32(Handle, GWL_STYLE, style & ~WS_HSCROLL);
            }
            base.WndProc(ref m);
        }

        protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Theme.Surface2)) e.Graphics.FillRectangle(b, e.Bounds);
            Rectangle r = new Rectangle(e.Bounds.X + 12, e.Bounds.Y, e.Bounds.Width - 14, e.Bounds.Height);
            using (Font f = new Font("Segoe UI Semibold", 8.5f))
                TextRenderer.DrawText(e.Graphics, e.Header.Text.ToUpperInvariant(), f, r, Theme.Faint,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            using (Pen p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        }

        protected override void OnDrawItem(DrawListViewItemEventArgs e) { e.DrawDefault = false; }

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
        {
            Graphics g = e.Graphics;
            Finding f = e.Item.Tag as Finding;
            Sev lvl = f != null ? f.Level : Sev.Info;
            Color lc = Theme.Level(lvl);
            bool sel = e.Item.Selected;
            Color bg = sel ? Theme.Mix(Theme.Surface, Theme.Accent, 0.13f) : (e.ItemIndex % 2 == 0 ? Theme.Surface : Color.FromArgb(21, 24, 33));
            using (SolidBrush b = new SolidBrush(bg)) g.FillRectangle(b, e.Bounds);

            if (e.ColumnIndex == 0)
            {
                if (sel) using (SolidBrush ab = new SolidBrush(Theme.Accent)) g.FillRectangle(ab, e.Bounds.X, e.Bounds.Y, 3, e.Bounds.Height);
                Theme.Smooth(g);
                using (Font pf = new Font("Segoe UI Semibold", 8.5f))
                {
                    string t = e.SubItem.Text;
                    Size ts = TextRenderer.MeasureText(t, pf);
                    float h = Math.Min(e.Bounds.Height - 8, ts.Height + 6);
                    RectangleF pill = new RectangleF(e.Bounds.X + 12, e.Bounds.Y + (e.Bounds.Height - h) / 2f, ts.Width + 14, h);
                    using (System.Drawing.Drawing2D.GraphicsPath p = Theme.Round(pill, h / 2))
                    {
                        using (SolidBrush pb = new SolidBrush(Color.FromArgb(lvl >= Sev.Medium ? 38 : 22, lc))) g.FillPath(pb, p);
                        using (Pen pp = new Pen(Color.FromArgb(lvl >= Sev.Medium ? 120 : 60, lc))) g.DrawPath(pp, p);
                    }
                    TextRenderer.DrawText(g, t, pf, Rectangle.Round(pill), lc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                return;
            }

            Color fg = e.ColumnIndex == 2 ? (lvl >= Sev.High ? Theme.Fg : Theme.Mix(Theme.Fg, Theme.Dim, 0.4f)) : Theme.Dim;
            Rectangle r = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 14, e.Bounds.Height);
            TextRenderer.DrawText(g, e.SubItem.Text, Font, r, fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Список «заголовок + пояснение» с номерами или значками, в одну или две колонки.</summary>
    public class InfoList : Control
    {
        public enum Kind { Number, Icon }
        public Kind Style = Kind.Number;
        public int Columns = 1;
        private readonly List<string[]> _items = new List<string[]>();
        private readonly Font _head = new Font("Segoe UI Semibold", 10f);
        private readonly Font _sub = new Font("Segoe UI", 9f);

        public InfoList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        public void Add(string head, string sub) { _items.Add(new string[] { head, sub }); }

        private float Scale(Control c)
        {
            using (Graphics g = c.CreateGraphics()) return Math.Max(1f, g.DpiX / 96f);
        }

        private int ItemHeight(string[] it, int textW)
        {
            int h1 = TextRenderer.MeasureText(it[0], _head, new Size(textW, int.MaxValue), TextFormatFlags.WordBreak).Height;
            int h2 = TextRenderer.MeasureText(it[1], _sub, new Size(textW, int.MaxValue), TextFormatFlags.WordBreak).Height;
            return h1 + h2 + 2;
        }

        public int PreferredHeight(int width, Control host)
        {
            float s = Scale(host);
            int colW = (width - (int)(24 * s) * (Columns - 1)) / Columns;
            int textW = colW - (int)(40 * s);
            int total = 0;
            for (int i = 0; i < _items.Count; i += Columns)
            {
                int row = 0;
                for (int c = 0; c < Columns && i + c < _items.Count; c++) row = Math.Max(row, ItemHeight(_items[i + c], textW));
                total += row + (int)(18 * s);
            }
            return total;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null && Parent is Card ? ((Card)Parent).Fill : Theme.Bg);
            Theme.Smooth(g);
            float s = Scale(this);
            int colW = (Width - (int)(24 * s) * (Columns - 1)) / Columns;
            int textW = colW - (int)(40 * s);
            int y = 0;
            for (int i = 0; i < _items.Count; i += Columns)
            {
                int row = 0;
                for (int c = 0; c < Columns && i + c < _items.Count; c++)
                {
                    string[] it = _items[i + c];
                    int x = c * (colW + (int)(24 * s));
                    float d = 26 * s;
                    RectangleF ic = new RectangleF(x, y + 1, d, d);
                    if (Style == Kind.Number)
                    {
                        using (System.Drawing.Drawing2D.GraphicsPath p = Theme.Round(ic, d / 2))
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(36, Theme.Accent))) g.FillPath(b, p);
                        using (Font nf = new Font("Segoe UI Semibold", 9.5f))
                            TextRenderer.DrawText(g, (i + c + 1).ToString(), nf, Rectangle.Round(ic), Theme.Accent2,
                                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    }
                    else
                    {
                        using (System.Drawing.Drawing2D.GraphicsPath p = Theme.Round(ic, 7 * s))
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(30, Theme.Accent))) g.FillPath(b, p);
                        using (Pen pen = new Pen(Theme.Accent2, 1.6f * s))
                        {
                            pen.StartCap = System.Drawing.Drawing2D.LineCap.Round; pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                            g.DrawLines(pen, new PointF[] {
                                new PointF(ic.X + d * 0.28f, ic.Y + d * 0.52f),
                                new PointF(ic.X + d * 0.45f, ic.Y + d * 0.68f),
                                new PointF(ic.X + d * 0.74f, ic.Y + d * 0.34f) });
                        }
                    }
                    int tx = x + (int)(40 * s);
                    int h1 = TextRenderer.MeasureText(it[0], _head, new Size(textW, int.MaxValue), TextFormatFlags.WordBreak).Height;
                    TextRenderer.DrawText(g, it[0], _head, new Rectangle(tx, y, textW, h1), Theme.Fg, TextFormatFlags.WordBreak);
                    int h2 = TextRenderer.MeasureText(it[1], _sub, new Size(textW, int.MaxValue), TextFormatFlags.WordBreak).Height;
                    TextRenderer.DrawText(g, it[1], _sub, new Rectangle(tx, y + h1 + 2, textW, h2), Theme.Dim, TextFormatFlags.WordBreak);
                    row = Math.Max(row, h1 + h2 + 2);
                }
                y += row + (int)(18 * s);
            }
        }
    }
}
