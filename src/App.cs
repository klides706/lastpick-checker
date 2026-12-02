using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace LastPickChecker
{
    public static class App
    {
        public const string Version = "1.9.0";   // релизы на GitHub: v1.8.3 → v1.9.0

        /// <summary>Куда отправляется готовый отчёт. Эндпоинт на сайте: api/checker.php</summary>
        public const string UploadUrl = "https://lastpick.ru/api/checker.php";

        /// <summary>Порядок важен: SystemCheck первым (даёт дату установки ОС), AntiForensicsCheck последним.</summary>
        public static List<ICheck> All()
        {
            List<ICheck> l = new List<ICheck>();
            l.Add(new SystemCheck());
            l.Add(new FileScanCheck());
            l.Add(new UsnCheck());
            l.Add(new ShellBagsCheck());
            l.Add(new RecycleBinCheck());
            l.Add(new RecentActivityCheck());
            l.Add(new PrefetchCheck());
            l.Add(new BamCheck());
            l.Add(new UserAssistCheck());
            l.Add(new ShimcacheCheck());
            l.Add(new MuiCacheCheck());
            l.Add(new EventLogCheck());
            l.Add(new DefenderCheck());
            l.Add(new ProcessCheck());
            l.Add(new DriverCheck());
            l.Add(new UsbCheck());
            l.Add(new StartupCheck());
            l.Add(new MinecraftCheck());
            l.Add(new JavaMemoryCheck());
            l.Add(new NetworkCheck());
            l.Add(new ScreenCheck());
            l.Add(new AntiForensicsCheck());
            return l;
        }

        /// <summary>Прогоняет все проверки. uiInvoke нужен для тех, что требуют потока интерфейса.</summary>
        public static void RunAll(Session s, Action<int, int, string> progress, Action<Action> uiInvoke)
        {
            List<ICheck> checks = All();
            int i = 0;

            foreach (ICheck c in checks)
            {
                i++;
                CheckResult r = new CheckResult();
                r.Name = c.Name;
                r.Category = c.Category;
                s.Results.Add(r);

                if (progress != null) progress(i, checks.Count, c.Name);

                if (c.NeedsAdmin && !s.IsAdmin)
                {
                    r.Skipped = true;
                    r.SkipReason = "Проверка требует прав администратора. Перезапустите программу через «Запуск от имени администратора».";
                    continue;
                }

                Ctx ctx = new Ctx();
                ctx.S = s;
                ctx.R = r;
                ctx.Progress = delegate (string text)
                {
                    if (progress != null) progress(i, checks.Count, c.Name + " — " + text);
                };

                Stopwatch sw = Stopwatch.StartNew();
                try
                {
                    if (c.NeedsUiThread && uiInvoke != null)
                    {
                        Exception inner = null;
                        uiInvoke(delegate
                        {
                            try { c.Run(ctx); }
                            catch (Exception ex) { inner = ex; }
                        });
                        if (inner != null) throw inner;
                    }
                    else c.Run(ctx);
                }
                catch (Exception e)
                {
                    r.Error = e.GetType().Name + ": " + e.Message;
                }
                sw.Stop();
                r.ElapsedMs = sw.ElapsedMilliseconds;
            }
        }

        public static string MakeOutDir(string nick)
        {
            string safe = "";
            foreach (char c in (nick ?? "").ToCharArray())
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-') safe += c;
            if (safe.Length == 0) safe = "igrok";

            // Никаких следов на рабочем столе: проверка идёт под демонстрацией экрана,
            // файлы нужны только чтобы показать отчёт по кнопке. Временная папка чистится Windows.
            string baseDir = Path.Combine(Path.GetTempPath(), "LastPick-Checker");
            string dir = Path.Combine(baseDir, safe + "_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        public static void OpenPath(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch { }
        }
    }
}
