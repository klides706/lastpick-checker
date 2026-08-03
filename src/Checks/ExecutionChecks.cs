using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace LastPickChecker
{
    /// <summary>Счётчики одной проверки «что запускалось».</summary>
    public class ExecStats
    {
        public int Total;
        public int Flagged;
        public int Missing;
        public int MinorShown;

        /// <summary>Сколько «просто удалённых» программ показывать, прежде чем свернуть в сводку.</summary>
        public const int MinorBudget = 40;
    }

    /// <summary>Общая логика: «вот этот exe запускался» — оценить и вывести.</summary>
    public static class ExecReport
    {
        public static bool Emit(Ctx ctx, string path, DateTime when, string extra, ExecStats st)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string clean = Util.DevToDos(path).Trim();
            ctx.S.AddExecuted(clean);

            List<Hit> hits = Sig.Scan(clean);
            bool checkable = clean.Length > 3 && clean[1] == ':' && clean.IndexOf('\\') > 0;
            bool gone = checkable && !File.Exists(clean);
            bool shady = Sig.IsShadyLocation(clean);
            bool recent = when != DateTime.MinValue && (DateTime.Now - when).TotalDays <= 14;

            if (gone) st.Missing++;

            // Без совпадения по базе читов запись не показываем вообще: «программу удалили»
            // и «запуск из Загрузок» — это обычные установщики, их на любой машине сотни.
            if (hits.Count == 0) return false;

            Sev lvl = Sig.Worst(hits);

            string note = "";
            if (hits.Count > 0) note += "Совпадения: " + Sig.Words(hits) + "\r\n";

            if (gone)
            {
                // Удалённый файл сам по себе — обычное дело (удалили программу).
                // Тревожно, когда это свежий запуск, странное место или есть совпадения по базе.
                note += "Файла уже нет на диске — программу запускали и потом удалили.\r\n";
                if (hits.Count > 0)
                    lvl = lvl < Sev.Critical ? (Sev)((int)lvl + 1) : Sev.Critical;
                else if (recent || shady)
                    lvl = Sev.Medium;
                else
                    lvl = Sev.Low;
            }
            if (shady)
            {
                note += "Запуск из временной папки / Загрузок.\r\n";
                if (lvl < Sev.Low) lvl = Sev.Low;
            }
            if (recent && lvl >= Sev.Medium && when != DateTime.MinValue)
                note += "Запускалось " + Util.Ago(when) + ".\r\n";

            if (lvl <= Sev.Info) return false;


            st.Flagged++;
            ctx.Add(lvl, Path.GetFileName(clean),
                "Путь: " + clean +
                (when != DateTime.MinValue ? "\r\nЗапуск: " + Util.Time(when) + " (" + Util.Ago(when) + ")" : "") +
                (string.IsNullOrEmpty(extra) ? "" : "\r\n" + extra) +
                "\r\n" + note.Trim(), when);
            return true;
        }

        public static string Summary(ExecStats st, string source)
        {
            return "Записей: " + st.Total +
                "\r\nПомечено: " + st.Flagged +
                "\r\nФайл удалён после запуска: " + st.Missing +
                (st.MinorShown > ExecStats.MinorBudget
                    ? "\r\nМелких однотипных записей не выведено: " + (st.MinorShown - ExecStats.MinorBudget)
                    : "") +
                "\r\nИсточник: " + source;
        }
    }

    /// <summary>BAM — служба Windows, хранящая точное время последнего запуска каждой программы.</summary>
    public class BamCheck : ICheck
    {
        public string Name { get { return "BAM — время последнего запуска программ"; } }
        public string Category { get { return "Что запускалось"; } }
        public bool NeedsAdmin { get { return true; } }
        public bool NeedsUiThread { get { return false; } }

        public void Run(Ctx ctx)
        {
            string[] roots = {
                @"SYSTEM\CurrentControlSet\Services\bam\State\UserSettings",
                @"SYSTEM\CurrentControlSet\Services\bam\UserSettings"
            };

            ExecStats st = new ExecStats();

            foreach (string root in roots)
            {
                RegistryKey rk = Util.Open(RegistryHive.LocalMachine, root);
                if (rk == null) continue;
                using (rk)
                {
                    foreach (string sid in rk.GetSubKeyNames())
                    {
                        RegistryKey uk = null;
                        try { uk = rk.OpenSubKey(sid, false); }
                        catch { }
                        if (uk == null) continue;

                        using (uk)
                        {
                            foreach (string name in uk.GetValueNames())
                            {
                                if (name == "Version" || name == "SequenceNumber") continue;
                                byte[] data = Util.Bin(uk, name);
                                DateTime when = DateTime.MinValue;
                                if (data != null && data.Length >= 8)
                                    when = Util.FromFileTime(BitConverter.ToInt64(data, 0));

                                st.Total++;
                                ExecReport.Emit(ctx, name, when, "Источник: BAM (" + sid + ")", st);
                            }
                        }
                    }
                }
            }

            if (st.Total == 0)
                ctx.Add(Sev.Medium, "BAM пуст или недоступен",
                    "Не удалось прочитать HKLM\\SYSTEM\\...\\bam. Либо нет прав, либо ветку чистили.");
            else
                ctx.Add(Sev.Info, "Сводка BAM", ExecReport.Summary(st, "служба BAM, время последнего запуска"));
        }
    }

    /// <summary>UserAssist — счётчик запусков программ через проводник/меню Пуск.</summary>
    public class UserAssistCheck : ICheck
    {
        public string Name { get { return "UserAssist — запуски через проводник"; } }
        public string Category { get { return "Что запускалось"; } }
        public bool NeedsAdmin { get { return false; } }
        public bool NeedsUiThread { get { return false; } }

        public void Run(Ctx ctx)
        {
            ExecStats st = new ExecStats();

            List<RegistryKey> roots = new List<RegistryKey>();
            RegistryKey cur = Util.Open(RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist");
            if (cur != null) roots.Add(cur);
            foreach (string sid in Util.UserSids())
            {
                RegistryKey k = Util.Open(RegistryHive.Users,
                    sid + @"\Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist");
                if (k != null) roots.Add(k);
            }

            foreach (RegistryKey root in roots)
            {
                using (root)
                {
                    string[] guids;
                    try { guids = root.GetSubKeyNames(); }
                    catch { continue; }

                    foreach (string g in guids)
                    {
                        RegistryKey count = null;
                        try { count = root.OpenSubKey(g + "\\Count", false); }
                        catch { }
                        if (count == null) continue;

                        using (count)
                        {
                            foreach (string enc in count.GetValueNames())
                            {
                                string name = Expand(Util.Rot13(enc));
                                byte[] d = Util.Bin(count, enc);

                                int runs = 0;
                                DateTime when = DateTime.MinValue;
                                if (d != null && d.Length >= 68)
                                {
                                    runs = BitConverter.ToInt32(d, 4);
                                    when = Util.FromFileTime(BitConverter.ToInt64(d, 60));
                                }

                                st.Total++;
                                ExecReport.Emit(ctx, name, when,
                                    "Источник: UserAssist, запусков: " + runs, st);
                            }
                        }
                    }
                }
            }

            if (st.Total == 0)
            {
                ctx.Add(Sev.High, "UserAssist пуст",
                    "Нет ни одной записи о запуске программ. На живой системе так не бывает — ветку чистили.");
                ctx.S.Flag("UserAssist пуст");
            }
            else
                ctx.Add(Sev.Info, "Сводка UserAssist", ExecReport.Summary(st, "счётчик запусков проводника"));
        }

        private static string Expand(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            string[][] map = {
                new string[]{"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}", Environment.GetFolderPath(Environment.SpecialFolder.System)},
                new string[]{"{6D809377-6AF0-444B-8957-A3773F02200E}", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)},
                new string[]{"{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)},
                new string[]{"{F38BF404-1D43-42F2-9305-67DE0B28FC23}", Environment.GetFolderPath(Environment.SpecialFolder.Windows)},
                new string[]{"{D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27}", Environment.GetFolderPath(Environment.SpecialFolder.SystemX86)},
                new string[]{"{B4BFCC3A-DB2C-424C-B029-7FE99A87C641}", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)},
                new string[]{"{FDD39AD0-238F-46AF-ADB4-6C85480369C7}", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)},
                new string[]{"{374DE290-123F-4565-9164-39C4925E467B}", Util.Env("USERPROFILE") + "\\Downloads"},
                new string[]{"{9E3995AB-1F9C-4F13-B827-48B24B6C7174}", Util.Env("APPDATA") + "\\Microsoft\\Internet Explorer\\Quick Launch\\User Pinned"},
                new string[]{"{0139D44E-6AFE-49F2-8690-3DAFCAE6FFB8}", Util.Env("ProgramData") + "\\Microsoft\\Windows\\Start Menu"},
                new string[]{"{A77F5D77-2E2B-44C3-A6A2-ABA601054A51}", Util.Env("APPDATA") + "\\Microsoft\\Windows\\Start Menu"}
            };
            foreach (string[] kv in map)
            {
                if (s.StartsWith(kv[0], StringComparison.OrdinalIgnoreCase))
                    return kv[1] + s.Substring(kv[0].Length);
            }
            return s;
        }
    }

    /// <summary>MuiCache — пути программ, которые хотя бы раз показывали окно.</summary>
    public class MuiCacheCheck : ICheck
    {
        public string Name { get { return "MuiCache — известные системе программы"; } }
        public string Category { get { return "Что запускалось"; } }
        public bool NeedsAdmin { get { return false; } }
        public bool NeedsUiThread { get { return false; } }

        public void Run(Ctx ctx)
        {
            ExecStats st = new ExecStats();
            string sub = @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache";

            List<RegistryKey> keys = new List<RegistryKey>();
            RegistryKey k0 = Util.Open(RegistryHive.CurrentUser, sub);
            if (k0 != null) keys.Add(k0);
            foreach (string sid in Util.UserSids())
            {
                RegistryKey k = Util.Open(RegistryHive.Users, sid + "\\" + sub);
                if (k != null) keys.Add(k);
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (RegistryKey k in keys)
            {
                using (k)
                {
                    string[] names;
                    try { names = k.GetValueNames(); }
                    catch { continue; }

                    foreach (string n in names)
                    {
                        string path = n;
                        int dot = path.LastIndexOf(".Friendly", StringComparison.OrdinalIgnoreCase);
                        if (dot < 0) dot = path.LastIndexOf(".Application", StringComparison.OrdinalIgnoreCase);
                        if (dot > 0) path = path.Substring(0, dot);
                        if (!seen.Add(path)) continue;

                        st.Total++;
                        ExecReport.Emit(ctx, path, DateTime.MinValue,
                            "Источник: MuiCache, отображаемое имя: " + Util.Trunc(Util.Str(k, n), 80), st);
                    }
                }
            }

            ctx.Add(Sev.Info, "Сводка MuiCache", ExecReport.Summary(st, "кэш имён приложений"));
        }
    }

    /// <summary>Shimcache (AppCompatCache) — пути и время exe, которые видела система. Переживает удаление файла.</summary>
    public class ShimcacheCheck : ICheck
    {
        public string Name { get { return "Shimcache — кэш совместимости приложений"; } }
        public string Category { get { return "Что запускалось"; } }
        public bool NeedsAdmin { get { return true; } }
        public bool NeedsUiThread { get { return false; } }

        public void Run(Ctx ctx)
        {
            RegistryKey k = Util.Open(RegistryHive.LocalMachine,
                @"SYSTEM\CurrentControlSet\Control\Session Manager\AppCompatCache");
            if (k == null)
            {
                ctx.Add(Sev.Low, "Shimcache недоступен", "Нет доступа к ветке AppCompatCache.");
                return;
            }

            byte[] blob;
            using (k) blob = Util.Bin(k, "AppCompatCache");

            if (blob == null || blob.Length < 64)
            {
                ctx.Add(Sev.Medium, "Shimcache пуст", "Значение AppCompatCache отсутствует или обнулено.");
                return;
            }

            ExecStats st = new ExecStats();

            for (int i = 0; i + 16 < blob.Length; i++)
            {
                // сигнатура записи "10ts"
                if (blob[i] != (byte)'1' || blob[i + 1] != (byte)'0' ||
                    blob[i + 2] != (byte)'t' || blob[i + 3] != (byte)'s') continue;

                try
                {
                    int p = i + 8;                                  // sig(4) + unknown(4)
                    int cellSize = BitConverter.ToInt32(blob, p); p += 4;
                    if (cellSize < 0 || cellSize > blob.Length) continue;

                    ushort pathLen = BitConverter.ToUInt16(blob, p); p += 2;
                    if (pathLen == 0 || pathLen > 1024 || p + pathLen > blob.Length) continue;

                    string path = System.Text.Encoding.Unicode.GetString(blob, p, pathLen);
                    p += pathLen;

                    DateTime when = DateTime.MinValue;
                    if (p + 8 <= blob.Length) when = Util.FromFileTime(BitConverter.ToInt64(blob, p));

                    st.Total++;
                    ExecReport.Emit(ctx, path, when, "Источник: Shimcache", st);

                    i = i + 8 + cellSize;
                }
                catch { }
            }

            ctx.Add(Sev.Info, "Сводка Shimcache", ExecReport.Summary(st, "кэш совместимости приложений"));
        }
    }
}
