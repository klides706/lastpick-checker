using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace LastPickChecker
{
    public class MainForm : Form
    {
        private static readonly Color Bg = Color.FromArgb(13, 15, 20);
        private static readonly Color Panel = Color.FromArgb(20, 24, 36);
        private static readonly Color Line = Color.FromArgb(35, 40, 56);
        private static readonly Color Fg = Color.FromArgb(230, 232, 238);
        private static readonly Color Dim = Color.FromArgb(152, 162, 184);
        private static readonly Color Accent = Color.FromArgb(76, 175, 120);

        private Panel _start, _run, _done;

        private Button _go, _openReport, _openFolder, _close;
        private CheckBox _onlyImportant;
        private ListView _list;
        private TextBox _detail;
        private ProgressBar _bar;
        private Label _current, _verdict, _counts;
        private ListBox _log;

        private Session _session;
        private bool _isAdmin;

        public MainForm()
        {
            _isAdmin = Util.IsAdmin();

            Text = "LastPick — проверка ПК " + App.Version;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1050, 700);
            MinimumSize = new Size(820, 640);
            BackColor = Bg;
            ForeColor = Fg;
            Font = new Font("Segoe UI", 9.5f);

            BuildStart();
            BuildRun();
            BuildDone();

            Controls.Add(_start);
            Controls.Add(_run);
            Controls.Add(_done);
            Show(_start);
        }

        private void Show(Panel p)
        {
            _start.Visible = p == _start;
            _run.Visible = p == _run;
            _done.Visible = p == _done;
        }

        // ---------------- экран 1 ----------------

        private void BuildStart()
        {
            _start = NewPanel();

            Label h = Title("Проверка компьютера на читы");
            h.Location = new Point(28, 26);
            _start.Controls.Add(h);

            Label sub = Body(
                "Программа собирает следы работы Windows: какие программы запускались, какие файлы и папки " +
                "удалялись, что лежит в папке Minecraft, что работает прямо сейчас. Результат — отчёт, который " +
                "смотрит модератор LastPick.\r\n\r\n" +
                "Программа НИЧЕГО не меняет в системе и не читает личные документы, переписки и пароли. " +
                "Всё найденное показывается прямо в этом окне. На диск ничего не сохраняется — " +
                "отчёт создаётся только если модератор нажмёт кнопку.");
            sub.SetBounds(28, 74, 716, 130);
            _start.Controls.Add(sub);

            Label warn = Body(_isAdmin
                ? "✔ Запущено от имени администратора — доступны все проверки."
                : "⚠ Программа запущена БЕЗ прав администратора. Проверки удалённых файлов (USN-журнал), " +
                  "Prefetch, BAM и журналов Windows будут пропущены. Закройте программу и запустите " +
                  "правой кнопкой → «Запуск от имени администратора».");
            warn.ForeColor = _isAdmin ? Accent : Color.FromArgb(255, 165, 82);
            warn.SetBounds(28, 210, 716, 60);
            _start.Controls.Add(warn);

            _go = Btn("Начать проверку", true);
            _go.SetBounds(28, 292, 240, 46);
            _go.Click += delegate { StartRun(); };
            _start.Controls.Add(_go);
            Label note = Body("Проверка занимает от 1 до 5 минут. Не выключайте компьютер и не закрывайте окно.");
            note.SetBounds(28, 350, 716, 40);
            note.ForeColor = Dim;
            _start.Controls.Add(note);
        }

        // ---------------- экран 2 ----------------

        private void BuildRun()
        {
            _run = NewPanel();

            Label h = Title("Идёт проверка…");
            h.Location = new Point(28, 26);
            _run.Controls.Add(h);

            _current = Body("Подготовка");
            _current.SetBounds(28, 74, 716, 24);
            _run.Controls.Add(_current);

            _bar = new ProgressBar();
            _bar.SetBounds(28, 104, 986, 10);
            _bar.Style = ProgressBarStyle.Continuous;
            _bar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _run.Controls.Add(_bar);

            _log = new ListBox();
            _log.SetBounds(28, 132, 986, 520);
            _log.BackColor = Color.FromArgb(15, 18, 25);
            _log.ForeColor = Dim;
            _log.BorderStyle = BorderStyle.FixedSingle;
            _log.Font = new Font("Consolas", 9f);
            _log.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            _run.Controls.Add(_log);
        }

        // ---------------- экран 3 ----------------

        /// <summary>
        /// Экран результата. Модератор смотрит демонстрацию экрана, поэтому находки
        /// показываются прямо здесь: список сверху, подробности выбранной строки снизу.
        /// </summary>
        private void BuildDone()
        {
            _done = NewPanel();

            _verdict = Title("Проверка завершена");
            _verdict.SetBounds(20, 16, 1010, 34);
            _verdict.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _done.Controls.Add(_verdict);

            _counts = Body("");
            _counts.SetBounds(20, 52, 1010, 36);
            _counts.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _done.Controls.Add(_counts);

            _onlyImportant = new CheckBox();
            _onlyImportant.Text = "Только прямые улики. Снимите галочку — покажет всё собранное";
            _onlyImportant.Checked = true;
            _onlyImportant.ForeColor = Dim;
            _onlyImportant.BackColor = Color.Transparent;
            _onlyImportant.AutoSize = false;
            _onlyImportant.SetBounds(20, 92, 520, 24);
            _onlyImportant.CheckedChanged += delegate { FillList(); };
            _done.Controls.Add(_onlyImportant);

            _list = new ListView();
            _list.SetBounds(20, 120, 1010, 300);
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.MultiSelect = false;
            _list.HideSelection = false;
            _list.BackColor = Color.FromArgb(15, 18, 25);
            _list.ForeColor = Fg;
            _list.BorderStyle = BorderStyle.FixedSingle;
            _list.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            _list.Columns.Add("Уровень", 110);
            _list.Columns.Add("Проверка", 220);
            _list.Columns.Add("Что найдено", 300);
            _list.Columns.Add("Когда", 130);
            _list.Scrollable = true;
            _list.ShowItemToolTips = true;

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.BackColor = Color.FromArgb(24, 28, 40);
            menu.ForeColor = Fg;
            ToolStripMenuItem miOpen = new ToolStripMenuItem("Открыть расположение файла");
            miOpen.Click += delegate { OpenLocation(); };
            ToolStripMenuItem miCopy = new ToolStripMenuItem("Скопировать путь");
            miCopy.Click += delegate
            {
                string p = PathOfSelected();
                if (p.Length > 0) { try { Clipboard.SetText(p); } catch { } }
            };
            ToolStripMenuItem miCopyAll = new ToolStripMenuItem("Скопировать всю находку");
            miCopyAll.Click += delegate
            {
                try { if (_detail.Text.Length > 0) Clipboard.SetText(_detail.Text); } catch { }
            };
            menu.Items.Add(miOpen);
            menu.Items.Add(miCopy);
            menu.Items.Add(miCopyAll);
            _list.ContextMenuStrip = menu;

            _list.MouseDown += delegate (object s, MouseEventArgs e)
            {
                ListViewItem hit = _list.GetItemAt(e.X, e.Y);
                if (hit != null) hit.Selected = true;
            };
            _list.DoubleClick += delegate { OpenLocation(); };
            _list.SelectedIndexChanged += delegate { ShowDetail(); };
            _done.Controls.Add(_list);

            _detail = new TextBox();
            _detail.SetBounds(20, 428, 1010, 168);
            _detail.Multiline = true;
            _detail.ReadOnly = true;
            _detail.ScrollBars = ScrollBars.Vertical;
            _detail.BackColor = Color.FromArgb(15, 18, 25);
            _detail.ForeColor = Dim;
            _detail.BorderStyle = BorderStyle.FixedSingle;
            _detail.Font = new Font("Consolas", 9f);
            _detail.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            _done.Controls.Add(_detail);

            _openReport = Btn("Сохранить и открыть отчёт", true);
            _openReport.SetBounds(20, 608, 210, 38);
            _openReport.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            _openReport.Click += delegate
            {
                try
                {
                    App.OpenPath(Report.WriteHtml(_session));
                    Report.WriteJson(_session);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Не удалось создать отчёт:\r\n" + ex.Message,
                        "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            _done.Controls.Add(_openReport);

            _openFolder = Btn("Папка с отчётом", false);
            _openFolder.SetBounds(240, 608, 190, 38);
            _openFolder.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            _openFolder.Click += delegate { App.OpenPath(_session.OutDir); };
            _done.Controls.Add(_openFolder);

            _close = Btn("Закрыть", false);
            _close.SetBounds(440, 608, 130, 38);
            _close.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            _close.Click += delegate { Close(); };
            _done.Controls.Add(_close);
        }

        private void FillList()
        {
            if (_session == null) return;
            _list.BeginUpdate();
            _list.Items.Clear();

            List<KeyValuePair<CheckResult, Finding>> all = new List<KeyValuePair<CheckResult, Finding>>();
            foreach (CheckResult r in _session.Results)
                foreach (Finding f in r.Findings)
                    all.Add(new KeyValuePair<CheckResult, Finding>(r, f));

            all.Sort(delegate (KeyValuePair<CheckResult, Finding> a, KeyValuePair<CheckResult, Finding> b)
            {
                return b.Value.Level.CompareTo(a.Value.Level);
            });

            Sev min = _onlyImportant.Checked ? Sev.High : Sev.Info;
            foreach (KeyValuePair<CheckResult, Finding> kv in all)
            {
                if (kv.Value.Level < min) continue;

                ListViewItem it = new ListViewItem(Report.SevName(kv.Value.Level));
                it.SubItems.Add(kv.Key.Name);
                it.SubItems.Add(kv.Value.Title);
                it.SubItems.Add(kv.Value.When.HasValue && kv.Value.When.Value != DateTime.MinValue
                    ? Util.Time(kv.Value.When.Value) : "");
                it.ForeColor = LevelColor(kv.Value.Level);
                it.Tag = kv.Value;
                _list.Items.Add(it);
            }

            // Колонки под фактическую длину имён — модератор должен видеть название целиком,
            // список при необходимости прокручивается вбок
            if (_list.Items.Count > 0)
            {
                _list.AutoResizeColumn(1, ColumnHeaderAutoResizeStyle.ColumnContent);
                _list.AutoResizeColumn(2, ColumnHeaderAutoResizeStyle.ColumnContent);
                _list.AutoResizeColumn(3, ColumnHeaderAutoResizeStyle.ColumnContent);
                if (_list.Columns[3].Width < 140) _list.Columns[3].Width = 140;
                if (_list.Columns[2].Width < 320) _list.Columns[2].Width = 320;
            }

            _list.EndUpdate();

            if (_list.Items.Count > 0) _list.Items[0].Selected = true;
            else _detail.Text = _onlyImportant.Checked
                ? "Прямых улик не найдено — совпадений с базой читов нет.\r\nСнимите галочку, чтобы посмотреть всё собранное."
                : "Записей нет.";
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
                MessageBox.Show(this, "У этой находки нет пути к файлу — она собрана из реестра или журнала.",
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

                // Файла уже нет — открываем родительскую папку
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
                MessageBox.Show(this, "Не удалось открыть:\r\n" + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ShowDetail()
        {
            if (_list.SelectedItems.Count == 0) return;
            Finding f = _list.SelectedItems[0].Tag as Finding;
            if (f == null) return;

            _detail.Text = Report.SevName(f.Level) + " — " + f.Title +
                (f.When.HasValue && f.When.Value != DateTime.MinValue
                    ? "\r\nВремя: " + Util.Time(f.When.Value) : "") +
                "\r\n\r\n" + f.Detail;
        }

        private static Color LevelColor(Sev s)
        {
            switch (s)
            {
                case Sev.Critical: return Color.FromArgb(255, 107, 129);
                case Sev.High: return Color.FromArgb(255, 165, 82);
                case Sev.Medium: return Color.FromArgb(255, 224, 102);
                case Sev.Low: return Color.FromArgb(143, 214, 255);
                default: return Color.FromArgb(139, 147, 167);
            }
        }

        // ---------------- запуск ----------------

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
                MessageBox.Show(this, "Не удалось создать папку для отчёта:\r\n" + e.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            Show(_run);
            _bar.Value = 0;

            Thread t = new Thread(delegate ()
            {
                try
                {
                    App.RunAll(_session,
                        delegate (int i, int total, string name) { Progress(i, total, name); },
                        delegate (Action a) { Invoke(a); });

                    // Отчёт на диск не пишем — он создаётся только по кнопке
                    BeginInvoke(new Action(delegate { Finish(); }));
                }
                catch (Exception e)
                {
                    BeginInvoke(new Action(delegate
                    {
                        MessageBox.Show(this, "Проверка прервалась:\r\n" + e,
                            "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        Show(_start);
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
                    _bar.Maximum = total;
                    _bar.Value = Math.Min(i, total);
                    _current.Text = "[" + i + "/" + total + "] " + name;
                    _log.Items.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + name);
                    _log.TopIndex = _log.Items.Count - 1;
                }));
            }
            catch { }
        }

        private void Finish()
        {
            Sev worst = _session.Worst();
            string title;
            Color color;
            switch (worst)
            {
                case Sev.Critical:
                    title = "НАЙДЕНЫ ЧИТЫ — совпадения с базой"; color = Color.FromArgb(255, 107, 129); break;
                case Sev.High:
                    title = "Есть прямые улики — нужен разбор"; color = Color.FromArgb(255, 165, 82); break;
                case Sev.Medium:
                    title = "Прямых улик нет, есть записи для просмотра"; color = Color.FromArgb(255, 224, 102); break;
                default:
                    title = "Явных признаков не найдено"; color = Accent; break;
            }

            _verdict.Text = title;
            _verdict.ForeColor = color;

            int direct = _session.Count(Sev.Critical) + _session.Count(Sev.High);
            _counts.Text =
                "ПРЯМЫХ УЛИК: " + direct +
                "   (критично " + _session.Count(Sev.Critical) +
                ", опасно " + _session.Count(Sev.High) + ")" +
                "     фоновых записей: " + (_session.Count(Sev.Medium) + _session.Count(Sev.Low)) +
                "\r\nПроверок выполнено: " + _session.Results.Count +
                (_isAdmin ? "" : "  (часть пропущена — нет прав администратора)");

            FillList();
            Show(_done);
        }

        // ---------------- мелкие фабрики ----------------

        private Panel NewPanel()
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Fill;
            p.BackColor = Bg;
            return p;
        }

        private Label Title(string t)
        {
            Label l = new Label();
            l.Text = t;
            l.Font = new Font("Segoe UI Semibold", 17f);
            l.ForeColor = Fg;
            l.AutoSize = false;
            l.Size = new Size(716, 36);
            l.BackColor = Color.Transparent;
            return l;
        }

        private Label Body(string t)
        {
            Label l = new Label();
            l.Text = t;
            l.ForeColor = Fg;
            l.AutoSize = false;
            l.BackColor = Color.Transparent;
            return l;
        }

        private Label Label2(string t)
        {
            Label l = Body(t);
            l.ForeColor = Dim;
            l.Font = new Font("Segoe UI", 8.5f);
            return l;
        }

        private TextBox Input()
        {
            TextBox b = new TextBox();
            b.BackColor = Panel;
            b.ForeColor = Fg;
            b.BorderStyle = BorderStyle.FixedSingle;
            b.Font = new Font("Segoe UI", 11f);
            return b;
        }

        private Button Btn(string t, bool primary)
        {
            Button b = new Button();
            b.Text = t;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = primary ? 0 : 1;
            b.FlatAppearance.BorderColor = Line;
            b.BackColor = primary ? Accent : Panel;
            b.ForeColor = primary ? Color.FromArgb(10, 20, 14) : Fg;
            b.Font = new Font("Segoe UI Semibold", 10f);
            b.Cursor = Cursors.Hand;
            return b;
        }
    }
}
