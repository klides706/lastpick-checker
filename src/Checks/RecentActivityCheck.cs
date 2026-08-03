using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace LastPickChecker
{
    /// <summary>Корзина: файлы, которые удаляли «мягко». Имена и исходные пути лежат в $I-файлах.</summary>
    public class RecycleBinCheck : ICheck
    {
        public string Name { get { return "Корзина — удалённые файлы"; } }
        public string Category { get { return "Следы удалённого"; } }
        public bool NeedsAdmin { get { return true; } }
        public bool NeedsUiThread { get { return false; } }

        public void Run(Ctx ctx)
        {
            int found = 0, flagged = 0;

            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                if (d.DriveType != DriveType.Fixed) continue;
                string root;
                try
                {
                    if (!d.IsReady) continue;
                    root = Path.Combine(d.Name, "$Recycle.Bin");
                }
                catch { continue; }
                if (!Directory.Exists(root)) continue;

                string[] users;
                try { users = Directory.GetDirectories(root); }
                catch { continue; }

                foreach (string u in users)
                {
                    string[] items;
                    try { items = Directory.GetFiles(u, "$I*"); }
                    catch { continue; }

                    foreach (string i in items)
                    {
                        string orig;
                        DateTime when;
                        long size;
                        if (!ParseInfo(i, out orig, out when, out size)) continue;
                        found++;

                        List<Hit> hits = Sig.Scan(orig);
                        bool hot = Sig.IsHotExtension(orig);
                        if (hits.Count == 0 && !hot) continue;

                        Sev lvl = Sev.Low;
                        foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                        if (hits.Count == 0 && hot) lvl = Sev.Low;

                        ctx.S.AddDeleted(orig, when, "Корзина");
                        ctx.Add(lvl, "В корзину: " + Path.GetFileName(orig),
                            "Исходный путь: " + orig +
                            "\r\nУдалён: " + Util.Time(when) + " (" + Util.Ago(when) + ")" +
                            "\r\nРазмер: " + Util.HumanSize(size) +
                            (hits.Count > 0 ? "\r\nСовпадения: " + Sig.Words(hits) : ""), when);
                        flagged++;
                    }
                }
            }

            ctx.Add(Sev.Info, "Сводка корзины",
                "Записей в корзине: " + found + "\r\nПоказано интересных: " + flagged +
                (found == 0 ? "\r\nКорзина пуста — сама по себе это не улика, но в сочетании с чистым Prefetch показательно." : ""));
        }

        private bool ParseInfo(string path, out string orig, out DateTime when, out long size)
        {
            orig = ""; when = DateTime.MinValue; size = 0;
            try
            {
                byte[] b = File.ReadAllBytes(path);
                if (b.Length < 24) return false;

                long ver = BitConverter.ToInt64(b, 0);
                size = BitConverter.ToInt64(b, 8);
                when = Util.FromFileTime(BitConverter.ToInt64(b, 16));

                if (ver >= 2 && b.Length > 28)
                {
                    int chars = BitConverter.ToInt32(b, 24);
                    if (chars <= 0 || 28 + chars * 2 > b.Length) return false;
                    orig = Encoding.Unicode.GetString(b, 28, chars * 2).TrimEnd('\0');
                }
                else
                {
                    int len = Math.Min(520, b.Length - 24);
                    orig = Encoding.Unicode.GetString(b, 24, len).TrimEnd('\0');
                    int z = orig.IndexOf('\0');
                    if (z >= 0) orig = orig.Substring(0, z);
                }
                return orig.Length > 0;
            }
            catch { return false; }
        }
    }

    /// <summary>Недавние документы, Jump Lists, RunMRU, TypedPaths — что открывали и куда ходили.</summary>
    public class RecentActivityCheck : ICheck
    {
        public string Name { get { return "Недавние файлы и пути (Recent, MRU)"; } }
        public string Category { get { return "Следы удалённого"; } }
        public bool NeedsAdmin { get { return false; } }
        public bool NeedsUiThread { get { return false; } }

        public void Run(Ctx ctx)
        {
            RecentFolder(ctx);
            JumpLists(ctx);
            RegistryMru(ctx);
        }

        private void RecentFolder(Ctx ctx)
        {
            string dir = Path.Combine(Util.Env("APPDATA"), @"Microsoft\Windows\Recent");
            if (!Directory.Exists(dir)) return;

            string[] links;
            try { links = Directory.GetFiles(dir, "*.lnk"); }
            catch { return; }

            int flagged = 0;
            foreach (string l in links)
            {
                string name = Path.GetFileNameWithoutExtension(l);
                DateTime when = Util.Modified(l);
                List<Hit> hits = Sig.Scan(name);

                string target = LinkTarget(l);
                if (!string.IsNullOrEmpty(target)) hits.AddRange(Sig.Scan(target));

                if (hits.Count == 0) continue;

                Sev lvl = Sev.Info;
                foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                if (lvl < Sev.Low) continue;

                ctx.Add(lvl, "Недавно открывалось: " + name,
                    "Ярлык: " + Path.GetFileName(l) +
                    (string.IsNullOrEmpty(target) ? "" : "\r\nЦель: " + Util.Trunc(target, 200)) +
                    "\r\nКогда: " + Util.Time(when) + " (" + Util.Ago(when) + ")" +
                    "\r\nСовпадения: " + Sig.Words(hits), when);
                flagged++;
            }

            if (links.Length == 0)
            {
                ctx.Add(Sev.Medium, "Папка «Недавние» пуста",
                    "Ни одного ярлыка в " + dir + ". Обычно там сотни записей — похоже на очистку.");
                ctx.S.Flag("Папка Recent пуста");
            }
            else
                ctx.Add(Sev.Info, "Сводка недавних файлов",
                    "Ярлыков: " + links.Length + "\r\nПомечено: " + flagged);
        }

        /// <summary>Грубо достаёт путь из .lnk — по строкам внутри файла.</summary>
        private string LinkTarget(string path)
        {
            try
            {
                byte[] b = File.ReadAllBytes(path);
                if (b.Length > 2 * 1024 * 1024) return "";
                string best = "";
                foreach (string s in Util.Utf16Strings(b, 6))
                    if (s.IndexOf(":\\", StringComparison.Ordinal) > 0 && s.Length > best.Length) best = s;
                if (best.Length == 0)
                    foreach (string s in Util.AsciiStrings(b, 6))
                        if (s.IndexOf(":\\", StringComparison.Ordinal) > 0 && s.Length > best.Length) best = s;
                return best;
            }
            catch { return ""; }
        }

        private void JumpLists(Ctx ctx)
        {
            string dir = Path.Combine(Util.Env("APPDATA"), @"Microsoft\Windows\Recent\AutomaticDestinations");
            if (!Directory.Exists(dir)) return;

            string[] files;
            try { files = Directory.GetFiles(dir); }
            catch { return; }

            int flagged = 0;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string f in files)
            {
                byte[] b;
                try
                {
                    if (Util.SizeOf(f) > 8 * 1024 * 1024) continue;
                    b = File.ReadAllBytes(f);
                }
                catch { continue; }

                DateTime when = Util.Modified(f);
                foreach (string s in Util.Utf16Strings(b, 6))
                {
                    if (s.IndexOf(":\\", StringComparison.Ordinal) < 0 && s.IndexOf(".jar", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    List<Hit> hits = Sig.Scan(s);
                    if (hits.Count == 0) continue;

                    Sev lvl = Sev.Info;
                    foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                    if (lvl < Sev.Medium) continue;
                    if (!seen.Add(s)) continue;
                    if (flagged++ > 80) return;

                    ctx.Add(lvl, "Jump List: " + Util.Trunc(s, 90),
                        "Файл списка переходов: " + Path.GetFileName(f) +
                        "\r\nИзменён: " + Util.Time(when) +
                        "\r\nСовпадения: " + Sig.Words(hits), when);
                }
            }
        }

        private void RegistryMru(Ctx ctx)
        {
            string exp = @"Software\Microsoft\Windows\CurrentVersion\Explorer\";
            DumpValues(ctx, exp + "RunMRU", "Win+R (RunMRU)");
            DumpValues(ctx, exp + "TypedPaths", "Адресная строка проводника");
            DumpBinary(ctx, exp + "RecentDocs", "Недавние документы");
            DumpBinary(ctx, exp + @"ComDlg32\OpenSavePidlMRU", "Диалоги открытия/сохранения");
            DumpBinary(ctx, exp + @"ComDlg32\LastVisitedPidlMRU", "Последние папки диалогов");
        }

        private void DumpValues(Ctx ctx, string path, string label)
        {
            RegistryKey k = Util.Open(RegistryHive.CurrentUser, path);
            if (k == null) return;
            using (k)
            {
                DateTime when = Util.KeyTime(k);
                foreach (string n in k.GetValueNames())
                {
                    string v = Util.Str(k, n);
                    if (string.IsNullOrEmpty(v)) continue;
                    List<Hit> hits = Sig.Scan(v);
                    if (hits.Count == 0) continue;

                    Sev lvl = Sev.Info;
                    foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                    ctx.Add(lvl, label + ": " + Util.Trunc(v, 90),
                        "Ключ: " + path + "\r\nИзменён: " + Util.Time(when) +
                        "\r\nСовпадения: " + Sig.Words(hits), when);
                }
            }
        }

        private void DumpBinary(Ctx ctx, string path, string label)
        {
            RegistryKey k = Util.Open(RegistryHive.CurrentUser, path);
            if (k == null) return;

            using (k)
            {
                Recurse(ctx, k, path, label, 0);
            }
        }

        private void Recurse(Ctx ctx, RegistryKey k, string path, string label, int depth)
        {
            if (depth > 3) return;
            DateTime when = Util.KeyTime(k);

            foreach (string n in k.GetValueNames())
            {
                byte[] b = Util.Bin(k, n);
                if (b == null || b.Length < 4) continue;

                foreach (string s in Util.Utf16Strings(b, 4))
                {
                    List<Hit> hits = Sig.Scan(s);
                    if (hits.Count == 0) continue;
                    Sev lvl = Sev.Info;
                    foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                    if (lvl < Sev.Medium) continue;

                    ctx.Add(lvl, label + ": " + Util.Trunc(s, 90),
                        "Ключ: " + path + "\r\nИзменён: " + Util.Time(when) +
                        "\r\nСовпадения: " + Sig.Words(hits), when);
                    break;
                }
            }

            string[] subs;
            try { subs = k.GetSubKeyNames(); }
            catch { return; }
            foreach (string s in subs)
            {
                RegistryKey c = null;
                try { c = k.OpenSubKey(s, false); }
                catch { }
                if (c == null) continue;
                using (c) Recurse(ctx, c, path + "\\" + s, label, depth + 1);
            }
        }
    }
}
