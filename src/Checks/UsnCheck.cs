using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace LastPickChecker
{
    /// <summary>
    /// Читает USN-журнал NTFS: имена файлов, УДАЛЁННЫХ за последние N дней, с точным временем.
    /// Плюс перечисляет MFT, чтобы восстановить полные пути по родительским записям.
    /// </summary>
    public class UsnCheck : ICheck
    {
        public string Name { get { return "Удалённые файлы (USN Journal NTFS)"; } }
        public string Category { get { return "Следы удалённого"; } }
        public bool NeedsAdmin { get { return true; } }
        public bool NeedsUiThread { get { return false; } }

        private const int DaysBack = 60;
        private const int MaxFindings = 300;
        private const int EnumTimeoutSec = 75;
        private const int ReadTimeoutSec = 60;

        private class Rec
        {
            public string Name;
            public ulong Parent;
            public DateTime When;
            public uint Reason;
        }

        public void Run(Ctx ctx)
        {
            List<string> drives = new List<string>();
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed) continue;
                    try { if (!d.IsReady || d.DriveFormat != "NTFS") continue; }
                    catch { continue; }
                    drives.Add(d.Name.Substring(0, 2));
                }
            }
            catch { }

            if (drives.Count == 0)
            {
                ctx.Add(Sev.Medium, "Нет NTFS-дисков", "USN-журнал недоступен — файловая система не NTFS.");
                return;
            }

            int total = 0;
            foreach (string drive in drives)
            {
                ctx.Say("USN: диск " + drive);
                try { total += ScanDrive(ctx, drive); }
                catch (Exception e)
                {
                    ctx.Add(Sev.Low, "Диск " + drive + ": журнал не прочитан", e.Message);
                }
            }

            if (total == 0)
                ctx.Add(Sev.Info, "Удалённых файлов интереса не найдено",
                    "За последние " + DaysBack + " дн. в журнале нет удалений с интересными расширениями или именами.");
        }

        private int ScanDrive(Ctx ctx, string drive)
        {
            IntPtr h = Native.CreateFileW("\\\\.\\" + drive, Native.GENERIC_READ,
                Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero,
                Native.OPEN_EXISTING, 0, IntPtr.Zero);

            if (h == Native.INVALID_HANDLE)
                throw new Exception("нет доступа к тому (нужны права администратора), код " + Marshal.GetLastWin32Error());

            try
            {
                Native.USN_JOURNAL_DATA jd = QueryJournal(h);

                Dictionary<ulong, KeyValuePair<string, ulong>> dirs = EnumDirectories(ctx, h, drive);
                List<Rec> deleted = ReadJournal(ctx, h, jd, drive);

                return Report(ctx, drive, dirs, deleted, jd);
            }
            finally
            {
                Native.CloseHandle(h);
            }
        }

        private Native.USN_JOURNAL_DATA QueryJournal(IntPtr h)
        {
            int size = Marshal.SizeOf(typeof(Native.USN_JOURNAL_DATA));
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                int ret;
                if (!Native.DeviceIoControl(h, Native.FSCTL_QUERY_USN_JOURNAL, IntPtr.Zero, 0, buf, size, out ret, IntPtr.Zero))
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err == 1179 || err == 1180 || err == 1181) // journal not active / deleted
                        throw new Exception("USN-журнал ОТКЛЮЧЁН или удалён (код " + err + ")");
                    throw new Exception("QUERY_USN_JOURNAL код " + err);
                }
                return (Native.USN_JOURNAL_DATA)Marshal.PtrToStructure(buf, typeof(Native.USN_JOURNAL_DATA));
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        /// <summary>Перечисляет MFT и запоминает только каталоги — этого хватает для сборки путей.</summary>
        private Dictionary<ulong, KeyValuePair<string, ulong>> EnumDirectories(Ctx ctx, IntPtr h, string drive)
        {
            Dictionary<ulong, KeyValuePair<string, ulong>> map = new Dictionary<ulong, KeyValuePair<string, ulong>>();

            int inSize = Marshal.SizeOf(typeof(Native.MFT_ENUM_DATA));
            IntPtr inBuf = Marshal.AllocHGlobal(inSize);
            int outSize = 1 << 20;
            IntPtr outBuf = Marshal.AllocHGlobal(outSize);
            byte[] managed = new byte[outSize];

            Native.MFT_ENUM_DATA med = new Native.MFT_ENUM_DATA();
            med.StartFileReferenceNumber = 0;
            med.LowUsn = 0;
            med.HighUsn = long.MaxValue;

            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                while (true)
                {
                    if (sw.Elapsed.TotalSeconds > EnumTimeoutSec) break;

                    Marshal.StructureToPtr(med, inBuf, false);
                    int ret;
                    if (!Native.DeviceIoControl(h, Native.FSCTL_ENUM_USN_DATA, inBuf, inSize, outBuf, outSize, out ret, IntPtr.Zero))
                        break; // ERROR_HANDLE_EOF — конец
                    if (ret <= 8) break;

                    Marshal.Copy(outBuf, managed, 0, ret);
                    med.StartFileReferenceNumber = BitConverter.ToUInt64(managed, 0);

                    int off = 8;
                    while (off < ret)
                    {
                        int len = BitConverter.ToInt32(managed, off);
                        if (len <= 0 || off + len > ret) break;

                        ulong frn, parent;
                        uint attrs, reason;
                        long ts;
                        string name;
                        if (ParseRecord(managed, off, out frn, out parent, out ts, out reason, out attrs, out name))
                        {
                            if ((attrs & Native.FILE_ATTRIBUTE_DIRECTORY) != 0 && !map.ContainsKey(frn))
                                map[frn] = new KeyValuePair<string, ulong>(name, parent);
                        }
                        off += len;
                    }
                }
            }
            catch { }
            finally
            {
                Marshal.FreeHGlobal(inBuf);
                Marshal.FreeHGlobal(outBuf);
            }

            ctx.Say("USN " + drive + ": каталогов в MFT — " + map.Count);
            return map;
        }

        private List<Rec> ReadJournal(Ctx ctx, IntPtr h, Native.USN_JOURNAL_DATA jd, string drive)
        {
            List<Rec> res = new List<Rec>();
            DateTime limit = DateTime.Now.AddDays(-DaysBack);

            int inSize = Marshal.SizeOf(typeof(Native.READ_USN_JOURNAL_DATA));
            IntPtr inBuf = Marshal.AllocHGlobal(inSize);
            int outSize = 1 << 20;
            IntPtr outBuf = Marshal.AllocHGlobal(outSize);
            byte[] managed = new byte[outSize];

            Native.READ_USN_JOURNAL_DATA rd = new Native.READ_USN_JOURNAL_DATA();
            rd.StartUsn = jd.LowestValidUsn;
            rd.ReasonMask = 0xFFFFFFFF;
            rd.ReturnOnlyOnClose = 0;
            rd.Timeout = 0;
            rd.BytesToWaitFor = 0;
            rd.UsnJournalID = jd.UsnJournalID;

            Stopwatch sw = Stopwatch.StartNew();
            DateTime earliest = DateTime.MaxValue;
            try
            {
                while (true)
                {
                    if (sw.Elapsed.TotalSeconds > ReadTimeoutSec) break;

                    Marshal.StructureToPtr(rd, inBuf, false);
                    int ret;
                    if (!Native.DeviceIoControl(h, Native.FSCTL_READ_USN_JOURNAL, inBuf, inSize, outBuf, outSize, out ret, IntPtr.Zero))
                        break;
                    if (ret <= 8) break;

                    Marshal.Copy(outBuf, managed, 0, ret);
                    long next = BitConverter.ToInt64(managed, 0);
                    if (next == rd.StartUsn) break;
                    rd.StartUsn = next;

                    int off = 8;
                    while (off < ret)
                    {
                        int len = BitConverter.ToInt32(managed, off);
                        if (len <= 0 || off + len > ret) break;

                        ulong frn, parent;
                        uint attrs, reason;
                        long ts;
                        string name;
                        if (ParseRecord(managed, off, out frn, out parent, out ts, out reason, out attrs, out name))
                        {
                            DateTime when = Util.FromFileTime(ts);
                            if (when != DateTime.MinValue && when < earliest) earliest = when;

                            bool isDelete = (reason & Native.USN_REASON_FILE_DELETE) != 0;
                            bool isRename = (reason & Native.USN_REASON_RENAME_OLD_NAME) != 0;
                            if ((isDelete || isRename) && when >= limit && (attrs & Native.FILE_ATTRIBUTE_DIRECTORY) == 0)
                            {
                                res.Add(new Rec { Name = name, Parent = parent, When = when, Reason = reason });
                            }
                        }
                        off += len;
                    }
                }
            }
            catch { }
            finally
            {
                Marshal.FreeHGlobal(inBuf);
                Marshal.FreeHGlobal(outBuf);
            }

            // Журнал — кольцевой буфер: на активном диске старые записи вытесняются сами,
            // и «журнал начинается вчера» — норма. Подозрительно только если места ещё вагон,
            // а записей нет: тогда журнал действительно удаляли (fsutil usn deletejournal).
            if (earliest != DateTime.MaxValue)
            {
                long used = jd.NextUsn - jd.LowestValidUsn;
                bool wrapped = jd.MaximumSize > 0 && used >= (long)(jd.MaximumSize / 2);
                bool shallow = (DateTime.Now - earliest).TotalDays < 3;

                if (shallow && !wrapped && ctx.S.OsInstall != DateTime.MinValue
                    && earliest > ctx.S.OsInstall.AddDays(1))
                {
                    ctx.Add(Sev.High, "Диск " + drive + ": USN-журнал похоже пересоздавали",
                        "Самая старая запись — " + Util.Time(earliest) + ", при этом журнал заполнен лишь на " +
                        Util.HumanSize(used) + " из " + Util.HumanSize((long)jd.MaximumSize) +
                        ", то есть вытеснить старые записи было нечему. Система стоит с " +
                        Util.Time(ctx.S.OsInstall) + ". Похоже на fsutil usn deletejournal.", earliest);
                    ctx.S.Flag("USN-журнал диска " + drive + " пересоздан " + Util.Time(earliest));
                }
                else
                {
                    ctx.Add(Sev.Info, "Диск " + drive + ": глубина журнала",
                        "Самая старая запись: " + Util.Time(earliest) + " (" + Util.Ago(earliest) + ").\r\n" +
                        "Занято " + Util.HumanSize(used) + " из " + Util.HumanSize((long)jd.MaximumSize) +
                        (wrapped ? " — журнал заполнен, старые записи вытеснены штатно." : " — журнал ещё не заполнен.") +
                        "\r\nГлубже этой даты удаления файлов на диске не проверить.", earliest);
                }
            }

            return res;
        }

        /// <summary>Разбирает USN_RECORD версии 2 или 3.</summary>
        private bool ParseRecord(byte[] b, int off, out ulong frn, out ulong parent,
            out long timestamp, out uint reason, out uint attrs, out string name)
        {
            frn = 0; parent = 0; timestamp = 0; reason = 0; attrs = 0; name = "";
            try
            {
                ushort major = BitConverter.ToUInt16(b, off + 4);
                int p;
                if (major == 2)
                {
                    frn = BitConverter.ToUInt64(b, off + 8);
                    parent = BitConverter.ToUInt64(b, off + 16);
                    timestamp = BitConverter.ToInt64(b, off + 32);
                    reason = BitConverter.ToUInt32(b, off + 40);
                    attrs = BitConverter.ToUInt32(b, off + 52);
                    p = off + 56;
                }
                else if (major == 3)
                {
                    frn = BitConverter.ToUInt64(b, off + 8);   // младшие 64 бита 128-битной ссылки
                    parent = BitConverter.ToUInt64(b, off + 24);
                    timestamp = BitConverter.ToInt64(b, off + 48);
                    reason = BitConverter.ToUInt32(b, off + 56);
                    attrs = BitConverter.ToUInt32(b, off + 68);
                    p = off + 72;
                }
                else return false;

                ushort nameLen = BitConverter.ToUInt16(b, p);
                ushort nameOff = BitConverter.ToUInt16(b, p + 2);
                if (nameLen == 0 || nameLen > 1024) return false;
                name = Encoding.Unicode.GetString(b, off + nameOff, nameLen);
                return true;
            }
            catch { return false; }
        }

        /// <summary>Файлы со сгенерированными именами — следов не несут.</summary>
        private static bool IsTempName(string name)
        {
            string n = name.ToLowerInvariant();
            if (n.EndsWith(".tmp", StringComparison.Ordinal)) return true;
            if (n.StartsWith("~", StringComparison.Ordinal)) return true;
            if (n.StartsWith("jna", StringComparison.Ordinal)) return true;
            int digits = 0;
            foreach (char ch in n) if (char.IsDigit(ch)) digits++;
            return digits >= 10;
        }

        /// <summary>Каталоги, где удаление файлов происходит постоянно и ничего не значит.</summary>
        private static bool IsNoise(string dir)
        {
            string d = dir.ToLowerInvariant();
            return d.Contains("\\appdata\\local\\temp")
                || d.Contains("\\appdata\\local\\packages")
                || d.Contains("\\appdata\\locallow")
                || d.Contains("\\windows\\")
                || d.Contains("\\programdata\\package cache")
                || d.Contains("\\program files\\windowsapps")
                || d.Contains("\\.gradle\\") || d.Contains("\\.m2\\") || d.Contains("\\.nuget\\")
                || d.Contains("\\node_modules\\") || d.Contains("\\.git\\")
                || d.Contains("\\cache\\") || d.Contains("\\caches\\") || d.Contains("cache2\\")
                || d.Contains("\\inetcache") || d.Contains("\\crashdumps")
                || d.Contains("\\code cache") || d.Contains("\\service worker")
                // каталоги сборки: тысячи .class/.jar появляются и удаляются при каждой компиляции
                || d.Contains("\\target\\") || d.Contains("\\build\\") || d.Contains("\\classes\\")
                || d.Contains("\\out\\") || d.Contains("\\bin\\") || d.Contains("\\obj\\")
                || d.EndsWith("\\target") || d.EndsWith("\\build") || d.EndsWith("\\classes");
        }

        private string ResolvePath(Dictionary<ulong, KeyValuePair<string, ulong>> dirs, ulong parent, string drive)
        {
            List<string> parts = new List<string>();
            ulong cur = parent;
            int guard = 0;
            while (guard++ < 64)
            {
                KeyValuePair<string, ulong> node;
                if (!dirs.TryGetValue(cur, out node)) break;
                if (node.Value == cur) break;
                parts.Insert(0, node.Key);
                cur = node.Value;
                if (parts.Count > 0 && parts[0] == ".") { parts.RemoveAt(0); break; }
            }
            if (parts.Count == 0) return drive + "\\???";
            return drive + "\\" + string.Join("\\", parts.ToArray());
        }

        private int Report(Ctx ctx, string drive, Dictionary<ulong, KeyValuePair<string, ulong>> dirs,
            List<Rec> deleted, Native.USN_JOURNAL_DATA jd)
        {
            int shown = 0;
            int skippedByLimit = 0;
            int totalInteresting = 0;

            // Свежие сверху
            deleted.Sort(delegate (Rec a, Rec b) { return b.When.CompareTo(a.When); });

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Rec r in deleted)
            {
                bool hot = Sig.IsHotExtension(r.Name);
                List<Hit> hits = Sig.Scan(r.Name);
                string dir = ResolvePath(dirs, r.Parent, drive);
                string full = dir + "\\" + r.Name;

                List<Hit> pathHits = Sig.Scan(dir);
                if (pathHits.Count > 0) hits.AddRange(pathHits);

                bool inMinecraft = dir.IndexOf(".minecraft", StringComparison.OrdinalIgnoreCase) >= 0
                                || dir.IndexOf(".lastpick", StringComparison.OrdinalIgnoreCase) >= 0
                                || dir.IndexOf("\\mods", StringComparison.OrdinalIgnoreCase) >= 0;

                if (!hot && hits.Count == 0 && !inMinecraft) continue;
                // Кэши браузеров, сборки и временные каталоги генерируют тысячи удалений в день —
                // они интересны только при совпадении по базе
                if (hits.Count == 0 && !inMinecraft && IsNoise(dir)) continue;
                // путь не восстановился (родительский каталог уже удалён) — без совпадений это мусор
                if (hits.Count == 0 && dir.EndsWith("???", StringComparison.Ordinal)) continue;
                // временные файлы библиотек: jna123456.dll, ~tmp, .tmp
                if (hits.Count == 0 && IsTempName(r.Name)) continue;
                totalInteresting++;

                string key = full + "|" + r.When.ToString("yyyyMMddHHmm");
                if (!seen.Add(key)) continue;

                if (shown >= MaxFindings) { skippedByLimit++; continue; }

                ctx.S.AddDeleted(full, r.When, "USN");

                Sev level = Sev.Info;
                string why;
                if (hits.Count > 0)
                {
                    foreach (Hit hh in hits) if (hh.Level > level) level = hh.Level;
                    why = "Совпадения: " + Sig.Words(hits);
                }
                else if (inMinecraft && hot)
                {
                    level = Sev.High;
                    why = "Файл удалён из папки Minecraft.";
                }
                else if (hot)
                {
                    bool userFolder = dir.IndexOf("\\desktop", StringComparison.OrdinalIgnoreCase) >= 0
                                   || dir.IndexOf("\\downloads", StringComparison.OrdinalIgnoreCase) >= 0
                                   || dir.IndexOf("\\загрузки", StringComparison.OrdinalIgnoreCase) >= 0
                                   || dir.IndexOf("\\рабочий стол", StringComparison.OrdinalIgnoreCase) >= 0
                                   || dir.IndexOf("\\documents", StringComparison.OrdinalIgnoreCase) >= 0;
                    level = userFolder ? Sev.Medium : Sev.Low;
                    why = "Исполняемый/архивный файл." + (userFolder ? " Удалён из пользовательской папки." : "");
                }
                else
                {
                    level = Sev.Low;
                    why = "";
                }

                if ((DateTime.Now - r.When).TotalHours < 6 && level < Sev.High && (hot || hits.Count > 0))
                {
                    level = level < Sev.Medium ? Sev.Medium : level;
                    why += " Удалён меньше 6 часов назад — прямо перед проверкой.";
                }

                string act = (r.Reason & Native.USN_REASON_FILE_DELETE) != 0 ? "удалён" : "переименован";
                ctx.Add(level, r.Name + " — " + act,
                    "Путь: " + full + "\r\nКогда: " + Util.Time(r.When) + " (" + Util.Ago(r.When) + ")" +
                    (string.IsNullOrEmpty(why) ? "" : "\r\n" + why.Trim()), r.When);
                shown++;
            }

            if (skippedByLimit > 0)
                ctx.Add(Sev.Info, "Диск " + drive + ": показаны не все",
                    "Ещё " + skippedByLimit + " подходящих записей не выведены (лимит " + MaxFindings + " на диск). Полный список — в JSON-отчёте.");

            ctx.Add(Sev.Info, "Диск " + drive + ": сводка по журналу",
                "Записей журнала об удалении за " + DaysBack + " дн.: " + deleted.Count +
                "\r\nИз них интересных: " + totalInteresting +
                "\r\nРазмер журнала: " + Util.HumanSize((long)jd.MaximumSize) +
                "\r\nКаталогов в MFT: " + dirs.Count);

            return totalInteresting;
        }
    }
}
