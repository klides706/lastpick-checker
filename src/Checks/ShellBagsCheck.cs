using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace LastPickChecker
{
    /// <summary>
    /// ShellBags: какие папки открывали в проводнике. Запись остаётся даже после удаления папки —
    /// поэтому «папка была, а сейчас её нет» здесь видно прямым текстом.
    /// </summary>
    public class ShellBagsCheck : ICheck
    {
        public string Name { get { return "ShellBags — история открытых папок"; } }
        public string Category { get { return "Следы удалённого"; } }
        public bool NeedsAdmin { get { return false; } }
        public bool NeedsUiThread { get { return false; } }

        private const int MaxNodes = 6000;

        private class Node
        {
            public string Path;
            public DateTime When;
        }

        private List<Node> _nodes;
        private int _visited;

        public void Run(Ctx ctx)
        {
            _nodes = new List<Node>();
            _visited = 0;

            string[] paths = {
                @"Software\Microsoft\Windows\Shell\BagMRU",
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\BagMRU",
                @"Software\Microsoft\Windows\ShellNoRoam\BagMRU"
            };

            foreach (string p in paths)
            {
                RegistryKey k = Util.Open(RegistryHive.CurrentUser, p);
                if (k == null) continue;
                using (k) Walk(k, "");
            }

            // Другие профили на машине (если проверяют под другой учёткой)
            foreach (string sid in Util.UserSids())
            {
                foreach (string p in paths)
                {
                    RegistryKey k = Util.Open(RegistryHive.Users, sid + "\\" + p);
                    if (k == null) continue;
                    using (k) Walk(k, "");
                }
            }

            if (_nodes.Count == 0)
            {
                ctx.Add(Sev.High, "ShellBags пуст",
                    "В реестре нет истории открытых папок. У живого ПК так не бывает: либо систему только что поставили, либо историю проводника чистили.");
                ctx.S.Flag("ShellBags пуст — история проводника вычищена");
                return;
            }

            int gone = 0, flagged = 0;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            _nodes.Sort(delegate (Node a, Node b) { return b.When.CompareTo(a.When); });

            foreach (Node n in _nodes)
            {
                if (string.IsNullOrEmpty(n.Path)) continue;
                if (!seen.Add(n.Path)) continue;

                List<Hit> hits = Sig.Scan(n.Path);
                bool exists = LooksLikeRealPath(n.Path) && Directory.Exists(n.Path);
                bool checkable = LooksLikeRealPath(n.Path);

                if (hits.Count > 0)
                {
                    Sev lvl = Sev.Info;
                    foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                    if (checkable && !exists && lvl < Sev.Critical) lvl = Sev.Critical;

                    ctx.Add(lvl, "Открывалась папка: " + n.Path,
                        "Последнее обращение: " + Util.Time(n.When) + " (" + Util.Ago(n.When) + ")" +
                        "\r\nСовпадения: " + Sig.Words(hits) +
                        (checkable ? (exists ? "\r\nПапка на месте." : "\r\nПАПКИ УЖЕ НЕТ на диске — её удалили, запись осталась.") : ""),
                        n.When);
                    flagged++;
                }
                else if (checkable && !exists && (DateTime.Now - n.When).TotalDays <= 30)
                {
                    gone++;
                    if (gone > 40) continue;
                    // Удалённая папка — рабочий материал для модератора, но не улика сама по себе:
                    // так выглядит любая распакованная и убранная папка.
                    bool fresh = (DateTime.Now - n.When).TotalHours <= 24;
                    ctx.Add(fresh ? Sev.Medium : Sev.Low, "Удалённая папка: " + n.Path,
                        "Открывалась " + Util.Time(n.When) + " (" + Util.Ago(n.When) + "), сейчас её на диске нет." +
                        (fresh ? "\r\nПапку удалили в последние сутки — прямо перед проверкой." : ""), n.When);
                }
            }

            if (gone > 40)
                ctx.Add(Sev.Info, "Удалённых папок больше, чем показано",
                    "Всего папок, которых уже нет на диске: " + gone + ". Показаны 40 самых свежих.");

            ctx.Add(Sev.Info, "Сводка ShellBags",
                "Записей о папках: " + _nodes.Count + "\r\nС совпадениями по базе: " + flagged +
                "\r\nУдалённых (за 30 дн.): " + gone);
        }

        private static bool LooksLikeRealPath(string p)
        {
            return p.Length > 3 && p[1] == ':' && p[2] == '\\'
                && p.IndexOf("{", StringComparison.Ordinal) < 0;
        }

        private void Walk(RegistryKey key, string prefix)
        {
            if (_visited++ > MaxNodes) return;

            DateTime when = Util.KeyTime(key);
            string[] subs;
            try { subs = key.GetSubKeyNames(); }
            catch { return; }

            foreach (string sub in subs)
            {
                int idx;
                if (!int.TryParse(sub, out idx)) continue;

                byte[] blob = Util.Bin(key, sub);
                string name = blob == null ? "" : ParseShellItem(blob);
                string full = Combine(prefix, name);

                if (!string.IsNullOrEmpty(full))
                    _nodes.Add(new Node { Path = full, When = when });

                RegistryKey child = null;
                try { child = key.OpenSubKey(sub, false); }
                catch { }
                if (child != null)
                {
                    using (child) Walk(child, full);
                }
            }
        }

        private static string Combine(string prefix, string name)
        {
            if (string.IsNullOrEmpty(name)) return prefix;
            if (name.Length >= 2 && name[1] == ':') return name.TrimEnd('\\');       // "C:\"
            if (string.IsNullOrEmpty(prefix)) return name;
            return prefix.TrimEnd('\\') + "\\" + name;
        }

        /// <summary>Достаёт человекочитаемое имя из бинарного ShellItem.</summary>
        public static string ParseShellItem(byte[] b)
        {
            if (b == null || b.Length < 4) return "";
            byte type = b[2];

            // Том: "C:\"
            if (type == 0x2F || (type & 0x70) == 0x20)
            {
                string s = ReadAscii(b, 3, 20);
                if (s.Length >= 2 && s[1] == ':') return s.TrimEnd('\\');
            }

            // Корневые объекты (Рабочий стол, Этот компьютер и т.д.) — по GUID
            if (type == 0x1F && b.Length >= 20)
            {
                try
                {
                    byte[] g = new byte[16];
                    Buffer.BlockCopy(b, 4, g, 0, 16);
                    string guid = new Guid(g).ToString("B").ToUpperInvariant();
                    string known = KnownFolder(guid);
                    return known;
                }
                catch { return ""; }
            }

            // Файл/папка: сначала длинное имя из блока BEEF0004
            string longName = ReadBeefName(b);
            if (!string.IsNullOrEmpty(longName)) return longName;

            // Иначе короткое имя 8.3 с фиксированного смещения
            if (b.Length > 14)
            {
                string s = ReadAscii(b, 14, 80);
                if (s.Length > 0) return s;
            }
            return "";
        }

        /// <summary>
        /// Длинное имя лежит в блоке-расширении с сигнатурой 0xBEEF0004.
        /// Смещение имени зависит от версии блока, поэтому считаем его по документированной раскладке,
        /// а не «самой длинной строкой» — иначе к имени приклеивается двоичный мусор.
        /// </summary>
        private static string ReadBeefName(byte[] b)
        {
            for (int sig = 4; sig + 4 <= b.Length; sig += 2)
            {
                if (b[sig] != 0x04 || b[sig + 1] != 0x00 || b[sig + 2] != 0xEF || b[sig + 3] != 0xBE)
                    continue;

                int block = sig - 4;                       // размер(2) + версия(2) идут до сигнатуры
                if (block < 0 || block + 2 > b.Length) continue;
                ushort version = BitConverter.ToUInt16(b, block + 2);

                int p = block + 8;                          // после сигнатуры
                p += 4;                                     // время создания (FAT)
                p += 4;                                     // время доступа (FAT)
                p += 2;                                     // неизвестное поле версии
                if (version >= 7) p += 2 + 8 + 8;            // неизв. + ссылка на файл + неизв.
                if (version >= 3) p += 2;                    // длина длинной строки
                if (version >= 9) p += 4;
                if (version >= 8) p += 4;

                if (version < 3 || p < 0 || p + 2 > b.Length) continue;

                string name = ReadUtf16(b, p);
                if (name.Length > 0) return name;
            }
            return "";
        }

        /// <summary>Читает UTF-16LE строку до нулевого символа.</summary>
        private static string ReadUtf16(byte[] b, int off)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = off; i + 1 < b.Length && sb.Length < 260; i += 2)
            {
                char c = (char)(b[i] | (b[i + 1] << 8));
                if (c == 0) break;
                if (char.IsControl(c)) break;
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static string ReadAscii(byte[] b, int off, int max)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = off; i < b.Length && sb.Length < max; i++)
            {
                if (b[i] == 0) break;
                if (b[i] < 32 || b[i] > 126) break;
                sb.Append((char)b[i]);
            }
            return sb.ToString();
        }

        private static string KnownFolder(string guid)
        {
            switch (guid)
            {
                case "{20D04FE0-3AEA-1069-A2D8-08002B30309D}": return "Этот компьютер";
                case "{B4BFCC3A-DB2C-424C-B029-7FE99A87C641}": return "Рабочий стол";
                case "{450D8FBA-AD25-11D0-98A8-0800361B1103}": return "Документы";
                case "{031E4825-7B94-4DC3-B131-E946B44C8DD5}": return "Библиотеки";
                case "{679F85CB-0220-4080-B29B-5540CC05AAB6}": return "Быстрый доступ";
                case "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}": return "Сеть";
                case "{645FF040-5081-101B-9F08-00AA002F954E}": return "Корзина";
                default: return "";
            }
        }
    }
}
