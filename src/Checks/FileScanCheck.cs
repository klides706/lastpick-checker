using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace LastPickChecker
{
    /// <summary>
    /// Обход пользовательских папок в поисках самих файлов читов.
    /// Артефакты запуска и USN ловят только то, что запускали или удалили, —
    /// свежескачанный архив, который ещё лежит в «Загрузках», ими не виден.
    /// </summary>
    public class FileScanCheck : ICheck
    {
        public string Name { get { return "Поиск файлов читов на диске"; } }
        public string Category { get { return "Следы удалённого"; } }
        public bool NeedsAdmin { get { return false; } }
        public bool NeedsUiThread { get { return false; } }

        private const int MaxFiles = 120000;
        private const int MaxDepth = 6;
        private const int TimeoutSec = 90;

        private static readonly string[] Interesting = {
            ".jar", ".exe", ".zip", ".rar", ".7z", ".dll", ".bat", ".cmd",
            ".ahk", ".lnk", ".msi", ".mrpack", ".txt", ".json", ".cfg"
        };

        private HashSet<string> _names;
        private int _dupes;
        private int _seen;
        private int _flagged;
        private Stopwatch _sw;

        public void Run(Ctx ctx)
        {
            _seen = 0;
            _flagged = 0;
            _dupes = 0;
            _names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _sw = Stopwatch.StartNew();

            List<string> roots = new List<string>();
            string profile = Util.Env("USERPROFILE");
            string[] sub = { "Downloads", "Загрузки", "Desktop", "Рабочий стол", "Documents",
                             "Документы", "Videos", "Видео", "Music", "OneDrive\\Desktop",
                             "OneDrive\\Рабочий стол", "OneDrive\\Documents", "AppData\\Roaming",
                             "AppData\\Local" };
            foreach (string s in sub) roots.Add(Path.Combine(profile, s));
            roots.Add(profile);
            roots.Add(Util.Env("TEMP"));
            roots.Add(Util.Env("PUBLIC"));

            // Корни дисков и типовые игровые каталоги
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    string r = d.RootDirectory.FullName;
                    roots.Add(r);
                    foreach (string g in new string[] { "Games", "Игры", "Minecraft", "Майнкрафт", "cheats", "читы" })
                        roots.Add(Path.Combine(r, g));
                }
            }
            catch { }

            HashSet<string> done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string r in roots)
            {
                if (string.IsNullOrEmpty(r) || !done.Add(r)) continue;
                if (!Directory.Exists(r)) continue;
                ctx.Say("сканирую " + r);
                Walk(ctx, r, 0);
                if (_sw.Elapsed.TotalSeconds > TimeoutSec) break;
            }

            ctx.Add(Sev.Info, "Сводка поиска по диску",
                "Просмотрено файлов и папок: " + _seen +
                "\r\nНайдено совпадений: " + _flagged +
                (_dupes > 0 ? "\r\nПовторов того же имени в других папках: " + _dupes : "") +
                (_sw.Elapsed.TotalSeconds > TimeoutSec ? "\r\nПоиск прерван по времени — просмотрены не все папки." : ""));
        }

        private void Walk(Ctx ctx, string dir, int depth)
        {
            if (depth > MaxDepth || _seen > MaxFiles) return;
            if (_sw.Elapsed.TotalSeconds > TimeoutSec) return;
            if (Skip(dir)) return;

            string[] files;
            try { files = Directory.GetFiles(dir); }
            catch { return; }

            foreach (string f in files)
            {
                _seen++;
                string name = Path.GetFileName(f);
                if (!Hot(name)) continue;
                Check(ctx, f, name, false);
            }

            string[] dirs;
            try { dirs = Directory.GetDirectories(dir); }
            catch { return; }

            foreach (string d in dirs)
            {
                _seen++;
                Check(ctx, d, Path.GetFileName(d), true);
                Walk(ctx, d, depth + 1);
            }
        }

        private void Check(Ctx ctx, string full, string name, bool isDir)
        {
            List<Hit> hits = Sig.Scan(name);
            if (hits.Count == 0) return;

            Sev lvl = Sig.Worst(hits);
            if (lvl < Sev.Medium) return;

            // Один и тот же автокликер лежит в десятке папок — показываем один раз
            if (!_names.Add(name)) { _dupes++; return; }

            _flagged++;
            if (_flagged > 200) return;

            DateTime made = isDir ? Directory.GetCreationTime(full) : Util.Created(full);
            DateTime mod = isDir ? Directory.GetLastWriteTime(full) : Util.Modified(full);

            ctx.Add(lvl, (isDir ? "Папка на диске: " : "Файл на диске: ") + name,
                "Полный путь: " + full +
                (isDir ? "" : "\r\nРазмер: " + Util.HumanSize(Util.SizeOf(full)) +
                              "\r\nSHA-1: " + Util.Sha1(full)) +
                "\r\nСоздан: " + Util.Time(made) + " (" + Util.Ago(made) + ")" +
                "\r\nИзменён: " + Util.Time(mod) +
                "\r\nСовпадения: " + Sig.Words(hits) +
                "\r\nЭто сам файл, лежащий на диске прямо сейчас.", made);
        }

        private static bool Hot(string name)
        {
            string n = name.ToLowerInvariant();
            foreach (string e in Interesting)
                if (n.EndsWith(e, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>Системные и служебные каталоги — там искать бессмысленно и долго.</summary>
        private static bool Skip(string dir)
        {
            string d = dir.ToLowerInvariant();
            return d.Contains("\\windows\\") || d.EndsWith("\\windows")
                || d.Contains("\\program files\\windowsapps")
                || d.Contains("\\$recycle.bin") || d.Contains("\\system volume information")
                || d.Contains("\\node_modules") || d.Contains("\\.git")
                || d.Contains("\\appdata\\local\\packages")
                || d.Contains("\\microsoft\\edge") || d.Contains("\\microsoft\\office")
                || d.Contains("\\nvidia corporation") || d.Contains("\\.gradle")
                || d.Contains("\\onedrive\\.");
        }
    }
}
