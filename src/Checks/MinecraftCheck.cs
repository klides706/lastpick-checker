using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace LastPickChecker
{
    /// <summary>Разбор папок Minecraft: моды, версии, логи, аргументы запуска, сторонние лаунчеры.</summary>
    public class MinecraftCheck : ICheck
    {
        public string Name { get { return "Minecraft — моды, версии, логи"; } }
        public string Category { get { return "Minecraft"; } }
        public bool NeedsAdmin { get { return false; } }
        public bool NeedsUiThread { get { return false; } }

        private static readonly string[] LogMarkers = {
            "javaagent", "-agentlib", "premain", "instrumentation",
            "killaura", "aimbot", "autoclicker", "xray", "wurst", "meteor", "liquidbounce",
            "vape", "sigma", "impact", "future", "rise", "novoline", "baritone",
            "classnotfound: net.minecraft", "mixin injection", "unable to transform",
            "cheat", "hack", "injected", "attach api"
        };

        public void Run(Ctx ctx)
        {
            List<string> dirs = FindGameDirs();

            if (dirs.Count == 0)
            {
                ctx.Add(Sev.Medium, "Папка Minecraft не найдена",
                    "Ни .minecraft, ни .lastpick-mc не обнаружены в стандартных местах. Игрок мог перенести папку — уточните вручную.");
                return;
            }

            foreach (string dir in dirs)
            {
                ctx.Say("Minecraft: " + dir);
                ctx.Add(Sev.Info, "Папка игры: " + dir,
                    "Создана: " + Util.Time(Directory.GetCreationTime(dir)) +
                    "\r\nИзменена: " + Util.Time(Directory.GetLastWriteTime(dir)));

                Mods(ctx, dir);
                Versions(ctx, dir);
                Logs(ctx, dir);
                Profiles(ctx, dir);
                DeletedInside(ctx, dir);
            }

            OtherLaunchers(ctx);
        }

        private List<string> FindGameDirs()
        {
            List<string> res = new List<string>();
            List<string> roots = new List<string>();
            roots.Add(Util.Env("APPDATA"));
            roots.Add(Util.Env("LOCALAPPDATA"));
            roots.Add(Util.Env("USERPROFILE"));
            roots.Add(Path.Combine(Util.Env("USERPROFILE"), "Desktop"));
            roots.Add(Path.Combine(Util.Env("USERPROFILE"), "Documents"));
            roots.Add(Path.Combine(Util.Env("USERPROFILE"), "Downloads"));
            roots.Add(Path.Combine(Util.Env("USERPROFILE"), "OneDrive\\Desktop"));
            roots.Add(Path.Combine(Util.Env("USERPROFILE"), "OneDrive\\Рабочий стол"));
            roots.Add(Util.Env("USERPROFILE") + "\\AppData\\Roaming");

            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                string[] subs;
                try { subs = Directory.GetDirectories(root); }
                catch { continue; }

                foreach (string s in subs)
                {
                    string n = Path.GetFileName(s).ToLowerInvariant();
                    bool game = n == ".minecraft" || n == "minecraft" || n == ".lastpick-mc"
                             || n.StartsWith(".lastpick", StringComparison.Ordinal);
                    if (!game) continue;
                    if (!res.Contains(s)) res.Add(s);
                }
            }

            // Диски: C:\Games\... и подобное, только два уровня
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    string[] top;
                    try { top = Directory.GetDirectories(d.RootDirectory.FullName); }
                    catch { continue; }
                    foreach (string t in top)
                    {
                        string n = Path.GetFileName(t).ToLowerInvariant();
                        if (n == ".minecraft" || n == "minecraft" || n == ".lastpick-mc")
                        { if (!res.Contains(t)) res.Add(t); continue; }
                        if (n != "games" && n != "игры" && n != "minecraft servers") continue;
                        try
                        {
                            foreach (string t2 in Directory.GetDirectories(t))
                            {
                                string n2 = Path.GetFileName(t2).ToLowerInvariant();
                                if (n2 == ".minecraft" || n2 == "minecraft" || n2 == ".lastpick-mc")
                                    if (!res.Contains(t2)) res.Add(t2);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }

            return res;
        }

        private void Mods(Ctx ctx, string dir)
        {
            List<string> modDirs = new List<string>();
            try
            {
                foreach (string d in Directory.GetDirectories(dir))
                {
                    string n = Path.GetFileName(d).ToLowerInvariant();
                    if (n == "mods" || n.StartsWith("mods-", StringComparison.Ordinal) ||
                        n == "resourcepacks" || n == "shaderpacks" || n == "config")
                        modDirs.Add(d);
                }
            }
            catch { }

            foreach (string md in modDirs)
            {
                List<string> jars = new List<string>();
                foreach (string f in Util.SafeFiles(md, "*.jar", SearchOption.AllDirectories)) jars.Add(f);
                foreach (string f in Util.SafeFiles(md, "*.zip", SearchOption.AllDirectories)) jars.Add(f);
                if (jars.Count == 0) continue;

                StringBuilder list = new StringBuilder();
                foreach (string j in jars)
                {
                    string rel = j.Substring(md.Length).TrimStart('\\');
                    string sha = Util.Sha1(j);
                    list.AppendLine(rel + "   " + Util.HumanSize(Util.SizeOf(j)) +
                        "   изменён " + Util.Time(Util.Modified(j)) + "   sha1=" + sha);

                    List<Hit> hits = Sig.Scan(rel);
                    List<string> inner = InnerNames(j);
                    foreach (string ent in inner) hits.AddRange(Sig.Scan(ent));

                    if (hits.Count == 0) continue;
                    Sev lvl = Sev.Info;
                    foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;

                    ctx.Add(lvl, "Подозрительный файл в " + Path.GetFileName(md) + ": " + Path.GetFileName(j),
                        "Путь: " + j +
                        "\r\nРазмер: " + Util.HumanSize(Util.SizeOf(j)) +
                        "\r\nИзменён: " + Util.Time(Util.Modified(j)) +
                        "\r\nSHA-1: " + sha +
                        "\r\nСовпадения: " + Sig.Words(hits), Util.Modified(j));
                }

                ctx.Add(Sev.Info, "Содержимое " + Path.GetFileName(md) + " (" + jars.Count + ")",
                    Util.Trunc(list.ToString(), 12000));
            }
        }

        /// <summary>Имена классов/файлов внутри jar — чит редко прячет их даже при переименовании файла.</summary>
        private List<string> InnerNames(string jar)
        {
            List<string> res = new List<string>();
            try
            {
                if (Util.SizeOf(jar) > 120L * 1024 * 1024) return res;
                using (FileStream fs = new FileStream(jar, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (ZipArchive z = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    int n = 0;
                    foreach (ZipArchiveEntry e in z.Entries)
                    {
                        res.Add(e.FullName);
                        if (++n > 4000) break;
                    }
                }
            }
            catch { }
            return res;
        }

        private void Versions(Ctx ctx, string dir)
        {
            string vd = Path.Combine(dir, "versions");
            if (!Directory.Exists(vd)) return;

            StringBuilder sb = new StringBuilder();
            int n = 0;
            try
            {
                foreach (string v in Directory.GetDirectories(vd))
                {
                    foreach (string j in Util.SafeFiles(v, "*.jar", SearchOption.TopDirectoryOnly))
                    {
                        n++;
                        sb.AppendLine(Path.GetFileName(v) + "\\" + Path.GetFileName(j) +
                            "   " + Util.HumanSize(Util.SizeOf(j)) +
                            "   изменён " + Util.Time(Util.Modified(j)) +
                            "   sha1=" + Util.Sha1(j));

                        // Клиентский jar правили после установки?
                        DateTime cr = Util.Created(j), mo = Util.Modified(j);
                        if (cr != DateTime.MinValue && mo != DateTime.MinValue && (mo - cr).TotalHours > 1)
                            ctx.Add(Sev.High, "Клиентский jar изменяли после установки: " + Path.GetFileName(v),
                                "Файл: " + j +
                                "\r\nСоздан: " + Util.Time(cr) + "\r\nИзменён: " + Util.Time(mo) +
                                "\r\nВ jar игры вписывали код — так ставят внутренние читы.", mo);

                        List<Hit> hits = Sig.Scan(Path.GetFileName(v));
                        if (hits.Count > 0)
                        {
                            Sev lvl = Sev.Info;
                            foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                            ctx.Add(lvl, "Версия игры с подозрительным именем: " + Path.GetFileName(v),
                                "Путь: " + v + "\r\nСовпадения: " + Sig.Words(hits));
                        }
                    }
                }
            }
            catch { }

            if (n > 0)
                ctx.Add(Sev.Info, "Установленные версии игры (" + n + ")", Util.Trunc(sb.ToString(), 8000));
        }

        private void Logs(Ctx ctx, string dir)
        {
            string ld = Path.Combine(dir, "logs");
            List<string> files = new List<string>();
            if (Directory.Exists(ld))
            {
                files.AddRange(Util.SafeFiles(ld, "*.log", SearchOption.TopDirectoryOnly));
                files.AddRange(Util.SafeFiles(ld, "*.log.gz", SearchOption.TopDirectoryOnly));
            }
            string cd = Path.Combine(dir, "crash-reports");
            if (Directory.Exists(cd))
                files.AddRange(Util.SafeFiles(cd, "*.txt", SearchOption.TopDirectoryOnly));

            int hitsTotal = 0;
            foreach (string f in files)
            {
                string text = ReadLog(f);
                if (string.IsNullOrEmpty(text)) continue;
                string low = text.ToLowerInvariant();

                foreach (string marker in LogMarkers)
                {
                    int i = low.IndexOf(marker, StringComparison.Ordinal);
                    if (i < 0) continue;

                    int from = Math.Max(0, i - 120);
                    int len = Math.Min(360, text.Length - from);
                    string frag = text.Substring(from, len).Replace("\r", " ").Replace("\n", " ");

                    Sev lvl = Sev.Medium;
                    List<Hit> hh = Sig.Scan(marker);
                    foreach (Hit h in hh) if (h.Level > lvl) lvl = h.Level;
                    if (marker.StartsWith("-agent", StringComparison.Ordinal) || marker == "javaagent" || marker == "premain")
                        lvl = Sev.Critical;

                    hitsTotal++;
                    ctx.Add(lvl, "В логе " + Path.GetFileName(f) + ": «" + marker + "»",
                        "Файл: " + f +
                        "\r\nИзменён: " + Util.Time(Util.Modified(f)) +
                        "\r\nФрагмент: …" + frag + "…", Util.Modified(f));

                    if (hitsTotal > 60) return;
                }
            }

            ctx.Add(Sev.Info, "Логи игры проверены",
                "Файлов просмотрено: " + files.Count + "\r\nСрабатываний по ключевым словам: " + hitsTotal);
        }

        private string ReadLog(string path)
        {
            try
            {
                if (Util.SizeOf(path) > 30L * 1024 * 1024) return "";
                if (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
                {
                    using (FileStream fs = File.OpenRead(path))
                    using (GZipStream gz = new GZipStream(fs, CompressionMode.Decompress))
                    using (StreamReader sr = new StreamReader(gz, Encoding.UTF8))
                        return sr.ReadToEnd();
                }
                return File.ReadAllText(path, Encoding.UTF8);
            }
            catch { return ""; }
        }

        private void Profiles(Ctx ctx, string dir)
        {
            string[] names = { "launcher_profiles.json", "launcher_profiles_microsoft_store.json", "launcher.properties", "options.txt" };
            foreach (string n in names)
            {
                string p = Path.Combine(dir, n);
                if (!File.Exists(p)) continue;
                string text;
                try { text = File.ReadAllText(p); }
                catch { continue; }

                string low = text.ToLowerInvariant();
                if (low.Contains("-javaagent") || low.Contains("-agentpath") || low.Contains("-agentlib") || low.Contains("-noverify"))
                    ctx.Add(Sev.Critical, "В " + n + " прописан аргумент инжекта",
                        "Файл: " + p + "\r\nВ настройках запуска игры сохранён -javaagent/-agentpath. " +
                        "Игрок настроил постоянный инжект стороннего кода в игру.");

                List<Hit> hits = Sig.Scan(text);
                if (hits.Count > 0)
                {
                    Sev lvl = Sev.Info;
                    foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                    if (lvl >= Sev.Medium)
                        ctx.Add(lvl, "Подозрительное содержимое " + n, "Файл: " + p + "\r\nСовпадения: " + Sig.Words(hits));
                }
            }
        }

        /// <summary>Сверяет удалённые файлы (USN/корзина) с папкой игры.</summary>
        private void DeletedInside(Ctx ctx, string dir)
        {
            List<DeletedFile> inside = new List<DeletedFile>();
            lock (ctx.S.Lock)
            {
                foreach (DeletedFile d in ctx.S.Deleted)
                    if (d.Path.IndexOf(Path.GetFileName(dir), StringComparison.OrdinalIgnoreCase) >= 0 ||
                        d.Path.StartsWith(dir, StringComparison.OrdinalIgnoreCase))
                        inside.Add(d);
            }
            if (inside.Count == 0) return;

            StringBuilder sb = new StringBuilder();
            int mods = 0;
            foreach (DeletedFile d in inside)
            {
                sb.AppendLine(Util.Time(d.When) + "   " + d.Path + "   [" + d.Source + "]");
                if (d.Path.IndexOf("\\mods", StringComparison.OrdinalIgnoreCase) >= 0) mods++;
            }

            ctx.Add(mods > 0 ? Sev.High : Sev.Medium,
                "Из папки игры удаляли файлы (" + inside.Count + ")",
                (mods > 0 ? "Из них " + mods + " — из папки модов.\r\n\r\n" : "") + Util.Trunc(sb.ToString(), 6000));
        }

        private void OtherLaunchers(Ctx ctx)
        {
            List<string> found = new List<string>();
            string[] roots = { Util.Env("APPDATA"), Util.Env("LOCALAPPDATA"), Util.Env("USERPROFILE"), Util.Env("ProgramFiles"), Util.Env("ProgramFiles(x86)") };

            foreach (string r in roots)
            {
                if (string.IsNullOrEmpty(r) || !Directory.Exists(r)) continue;
                string[] subs;
                try { subs = Directory.GetDirectories(r); }
                catch { continue; }
                foreach (string s in subs)
                {
                    string n = Path.GetFileName(s).ToLowerInvariant();
                    foreach (string l in Sig.Launchers)
                        if (n.Contains(l.Replace(" ", "")) || n.Contains(l))
                        {
                            string entry = s + "   (изменена " + Util.Time(Directory.GetLastWriteTime(s)) + ")";
                            if (!found.Contains(entry)) found.Add(entry);
                        }
                }
            }

            if (found.Count > 0)
                ctx.Add(Sev.Low, "Найдены сторонние лаунчеры/клиенты (" + found.Count + ")",
                    "Сами по себе нарушением не являются, но с них часто и ставят читы:\r\n" +
                    string.Join("\r\n", found.ToArray()));
        }
    }
}
