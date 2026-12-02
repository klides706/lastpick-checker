using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace LastPickChecker
{
    /// <summary>
    /// Снимки экранов чекера на тестовых данных — проверить вёрстку без прав администратора и без проверки.
    /// Сборка: tools\preview.bat. Запуск: Preview.exe &lt;папка&gt; → start.png, run.png, done.png, done-all.png.
    /// </summary>
    public static class Preview
    {
        [STAThread]
        public static void Main(string[] args)
        {
            try { Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string outDir = args.Length > 0 ? args[0] : Path.GetTempPath();
            Directory.CreateDirectory(outDir);

            MainForm f = new MainForm();
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-4000, 0);       // за краем экрана: снимаем через DrawToBitmap
            f.Show();
            Application.DoEvents();

            Snap(f, Path.Combine(outDir, "start.png"));
            f.ConsentDemo();
            Snap(f, Path.Combine(outDir, "start-consent.png"));

            f.ShowRunDemo(9, "Prefetch — разбор 214 файлов");
            Snap(f, Path.Combine(outDir, "run.png"));

            f.ShowResult(FakeSession(), new TimeSpan(0, 2, 37));
            Snap(f, Path.Combine(outDir, "done.png"));

            // Маленький экран (ноутбук 1366×768): окно в минимальном размере
            f.ClientSize = new Size(f.MinimumSize.Width, f.MinimumSize.Height - 40);
            Snap(f, Path.Combine(outDir, "done-small.png"));

            MainForm g = new MainForm();
            g.StartPosition = FormStartPosition.Manual;
            g.Location = new Point(-4000, 0);
            g.Show();
            g.ClientSize = new Size(g.MinimumSize.Width, g.MinimumSize.Height - 40);
            Snap(g, Path.Combine(outDir, "start-small.png"));
            g.Close();

            f.Close();
        }

        private static void Snap(Form f, string path)
        {
            for (int i = 0; i < 5; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(40); }
            using (Bitmap b = new Bitmap(f.ClientSize.Width, f.ClientSize.Height))
            {
                f.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                // DrawToBitmap снимает окно целиком, вместе с рамкой — обрезаем по клиентской области
                Point origin = f.PointToScreen(Point.Empty);
                int dx = origin.X - f.Left, dy = origin.Y - f.Top;
                using (Bitmap full = new Bitmap(f.Width, f.Height))
                {
                    f.DrawToBitmap(full, new Rectangle(0, 0, f.Width, f.Height));
                    using (Graphics g = Graphics.FromImage(b)) g.DrawImage(full, -dx, -dy);
                }
                b.Save(path, ImageFormat.Png);
            }
            Console.WriteLine(path);
        }

        private static Session FakeSession()
        {
            Session s = new Session();
            s.IsAdmin = true;
            s.Nick = "preview";
            s.Started = DateTime.Now.AddMinutes(-3);
            s.OutDir = Path.GetTempPath();
            Add(s, "Minecraft — моды, версии, логи", Sev.Critical, "Мод в mods: sodium-extra.jar (Meteor Client)",
                "Путь: C:\\Users\\Player\\AppData\\Roaming\\.lastpick-mc\\game\\mods\\sodium-extra.jar\r\nМод: meteor-client / Meteor Client   [Fabric]\r\n\r\nПочему: id мода «meteor-client» — это Meteor Client\r\n       файл назван «sodium-extra.jar», а внутри «meteor-client» — мод ПЕРЕИМЕНОВАН");
            Add(s, "Minecraft — память запущенной игры", Sev.Critical, "В памяти игры: Meteor Client (PID 14820)",
                "«meteordevelopment/meteorclient/» — 1840 раз\r\nИмя пакета классов этого клиента: JVM загрузила его код в игру.");
            Add(s, "Minecraft — моды, версии, логи", Sev.Critical, "Папка чит-клиента в игре: meteor-client (Meteor Client)",
                "Полный путь: C:\\Users\\Player\\AppData\\Roaming\\.lastpick-mc\\game\\meteor-client");
            Add(s, "Журнал USN (удалённые файлы)", Sev.High, "Удалён файл: wurst-7.41.jar",
                "Полный путь: C:\\Users\\Player\\Downloads\\wurst-7.41.jar");
            Add(s, "Prefetch", Sev.High, "Запускался: AUTOCLICKER.EXE (3 раза)", "Последний запуск 01.12.2026 18:02");
            Add(s, "Процессы", Sev.Medium, "javaw.exe (PID 14820) — без цифровой подписи", "Путь: C:\\Users\\Player\\jdk\\bin\\javaw.exe");
            Add(s, "Сеть", Sev.Medium, "В файле hosts есть записи (2)", "127.0.0.1 localhost");
            for (int i = 0; i < 6; i++) Add(s, "Автозагрузка", Sev.Low, "Программа в автозагрузке: Discord", "Путь: C:\\Users\\Player\\AppData\\Local\\Discord\\Update.exe");
            for (int i = 0; i < 30; i++) Add(s, "Система", Sev.Info, "Запись " + i, "—");
            return s;
        }

        private static void Add(Session s, string check, Sev lvl, string title, string detail)
        {
            CheckResult r = null;
            foreach (CheckResult x in s.Results) if (x.Name == check) r = x;
            if (r == null) { r = new CheckResult(); r.Name = check; s.Results.Add(r); }
            Finding f = new Finding();
            f.Level = lvl;
            f.Title = title;
            f.Detail = detail;
            f.When = DateTime.Now.AddHours(-5);
            r.Findings.Add(f);
        }
    }
}
