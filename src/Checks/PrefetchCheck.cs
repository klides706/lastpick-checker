using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace LastPickChecker
{
    /// <summary>
    /// Prefetch: что запускалось, когда и какие файлы при этом читалось. Внутри .pf лежат
    /// пути ко всем файлам, которые трогал процесс, — там всплывают удалённые .jar и .dll.
    /// </summary>
    public class PrefetchCheck : ICheck
    {
        public string Name { get { return "Prefetch — запуски и связанные файлы"; } }
        public string Category { get { return "Что запускалось"; } }
        public bool NeedsAdmin { get { return true; } }
        public bool NeedsUiThread { get { return false; } }

        public void Run(Ctx ctx)
        {
            RegistryKey pp = Util.Open(RegistryHive.LocalMachine,
                @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters");
            if (pp != null)
            {
                using (pp)
                {
                    int en = Util.Int(pp, "EnablePrefetcher", 3);
                    if (en == 0)
                    {
                        ctx.Add(Sev.High, "Prefetch ОТКЛЮЧЁН",
                            "EnablePrefetcher = 0. Windows перестала записывать, какие программы запускались. " +
                            "Штатно так не настраивают — это классический способ спрятать следы.");
                        ctx.S.Flag("Prefetch отключён в реестре");
                    }
                    else if (en != 3)
                        ctx.Add(Sev.Low, "Prefetch в нестандартном режиме", "EnablePrefetcher = " + en + " (норма 3).");
                }
            }

            string dir = Path.Combine(Util.Env("SystemRoot"), "Prefetch");
            if (!Directory.Exists(dir))
            {
                ctx.Add(Sev.Medium, "Папки Prefetch нет", "Каталог " + dir + " отсутствует.");
                return;
            }

            string[] files;
            try { files = Directory.GetFiles(dir, "*.pf"); }
            catch (Exception e)
            {
                ctx.Add(Sev.Medium, "Prefetch не прочитан", e.Message);
                return;
            }

            if (files.Length == 0)
            {
                ctx.Add(Sev.High, "Папка Prefetch пуста",
                    "Ни одного .pf файла. Либо систему только поставили, либо папку чистили вручную.");
                ctx.S.Flag("Папка Prefetch пуста");
                return;
            }

            // Свежие сверху
            Array.Sort(files, delegate (string a, string b)
            {
                return Util.Modified(b).CompareTo(Util.Modified(a));
            });

            int flagged = 0, refsFlagged = 0;
            DateTime newest = DateTime.MinValue, oldest = DateTime.MaxValue;

            foreach (string f in files)
            {
                string fname = Path.GetFileNameWithoutExtension(f);
                int dash = fname.LastIndexOf('-');
                string exe = dash > 0 ? fname.Substring(0, dash) : fname;
                DateTime last = Util.Modified(f);
                if (last > newest) newest = last;
                if (last < oldest) oldest = last;

                List<Hit> hits = Sig.Scan(exe);
                if (hits.Count > 0)
                {
                    Sev lvl = Sev.Info;
                    foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                    ctx.Add(lvl, "Запускалось: " + exe,
                        "Последний запуск: " + Util.Time(last) + " (" + Util.Ago(last) + ")" +
                        "\r\nСовпадения: " + Sig.Words(hits) +
                        "\r\nФайл трассы: " + Path.GetFileName(f), last);
                    flagged++;
                    ctx.S.AddExecuted(exe);
                }

                // Внутренние ссылки на файлы
                List<string> refs = ReadReferences(f);
                HashSet<string> seenRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string r in refs)
                {
                    if (!seenRefs.Add(r)) continue;
                    List<Hit> rh = Sig.Scan(r);
                    if (rh.Count == 0) continue;
                    Sev lvl = Sev.Info;
                    foreach (Hit h in rh) if (h.Level > lvl) lvl = h.Level;
                    if (lvl < Sev.Medium) continue;

                    string dos = Util.DevToDos(r);
                    bool gone = dos.Length > 3 && dos[1] == ':' && !File.Exists(dos);
                    ctx.Add(lvl, "Файл в трассе " + exe + ": " + Path.GetFileName(r),
                        "Полный путь: " + dos +
                        "\r\nПроцесс " + exe + " обращался к этому файлу (запуск " + Util.Time(last) + ")." +
                        "\r\nСовпадения: " + Sig.Words(rh) +
                        (gone ? "\r\nФайла на диске больше нет." : ""), last);
                    refsFlagged++;
                    if (refsFlagged > 120) break;
                }
                if (refsFlagged > 120) break;
            }

            ctx.Add(Sev.Info, "Сводка Prefetch",
                "Файлов трасс: " + files.Length +
                "\r\nСамая свежая: " + Util.Time(newest) +
                "\r\nСамая старая: " + Util.Time(oldest) +
                "\r\nПомечено программ: " + flagged + ", связанных файлов: " + refsFlagged);

            if (oldest != DateTime.MaxValue && ctx.S.OsInstall != DateTime.MinValue
                && (oldest - ctx.S.OsInstall).TotalDays > 3 && (DateTime.Now - oldest).TotalDays < 3)
            {
                ctx.Add(Sev.High, "Prefetch чистили",
                    "Самая старая трасса — " + Util.Time(oldest) + ", а система стоит с " + Util.Time(ctx.S.OsInstall) +
                    ". Старые записи кто-то удалил.");
                ctx.S.Flag("Старые записи Prefetch удалены");
            }
        }

        /// <summary>Достаёт из .pf пути вида \VOLUME{...}\USERS\... (файл сжат алгоритмом MAM на Win10+).</summary>
        private List<string> ReadReferences(string path)
        {
            List<string> res = new List<string>();
            try
            {
                byte[] raw = File.ReadAllBytes(path);
                byte[] data = raw;
                if (raw.Length > 8 && raw[0] == (byte)'M' && raw[1] == (byte)'A' && raw[2] == (byte)'M')
                {
                    byte[] un = Native.DecompressMam(raw);
                    if (un != null) data = un;
                    else return res;
                }

                foreach (string s in Util.Utf16Strings(data, 8))
                {
                    if (s.StartsWith("\\VOLUME{", StringComparison.OrdinalIgnoreCase) ||
                        s.StartsWith("\\DEVICE\\", StringComparison.OrdinalIgnoreCase))
                        res.Add(s);
                }
            }
            catch { }
            return res;
        }
    }
}
