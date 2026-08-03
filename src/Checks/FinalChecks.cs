using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace LastPickChecker
{
    /// <summary>Снимок всех экранов на момент проверки + буфер обмена.</summary>
    public class ScreenCheck : ICheck
    {
        public string Name { get { return "Снимок экрана и буфер обмена"; } }
        public string Category { get { return "Сейчас в системе"; } }
        public bool NeedsAdmin { get { return false; } }
        public bool NeedsUiThread { get { return true; } }

        public void Run(Ctx ctx)
        {
            int i = 0;
            foreach (Screen s in Screen.AllScreens)
            {
                i++;
                try
                {
                    Rectangle r = s.Bounds;
                    using (Bitmap bmp = new Bitmap(r.Width, r.Height))
                    {
                        using (Graphics g = Graphics.FromImage(bmp))
                            g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size, CopyPixelOperation.SourceCopy);

                        string file = Path.Combine(ctx.S.OutDir, "screen" + i + ".png");
                        bmp.Save(file, ImageFormat.Png);
                        ctx.S.Screenshots.Add(file);
                        ctx.Add(Sev.Info, "Снимок экрана " + i,
                            "Разрешение: " + r.Width + "x" + r.Height +
                            (s.Primary ? " (основной)" : "") + "\r\nФайл: " + Path.GetFileName(file));
                    }
                }
                catch (Exception e)
                {
                    ctx.Add(Sev.Low, "Снимок экрана " + i + " не сделан", e.Message);
                }
            }

            try
            {
                if (Clipboard.ContainsText())
                {
                    string t = Clipboard.GetText();
                    List<Hit> hits = Sig.Scan(t);
                    Sev lvl = Sev.Info;
                    foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                    ctx.Add(lvl, "Буфер обмена (текст)",
                        Util.Trunc(t, 1500) + (hits.Count > 0 ? "\r\n\r\nСовпадения: " + Sig.Words(hits) : ""));
                }
                else if (Clipboard.ContainsFileDropList())
                {
                    StringBuilder sb = new StringBuilder();
                    foreach (string f in Clipboard.GetFileDropList()) sb.AppendLine(f);
                    ctx.Add(Sev.Low, "В буфере обмена скопированы файлы", sb.ToString());
                }
            }
            catch { }
        }
    }

    /// <summary>Итог по зачистке следов: софт-чистильщики + всё, что накопили другие проверки.</summary>
    public class AntiForensicsCheck : ICheck
    {
        public string Name { get { return "Признаки зачистки следов"; } }
        public string Category { get { return "Итог" ; } }
        public bool NeedsAdmin { get { return false; } }
        public bool NeedsUiThread { get { return false; } }

        public void Run(Ctx ctx)
        {
            Installed(ctx);
            RegistryTweaks(ctx);

            // Итоговая сводка по флагам, собранным другими проверками
            List<string> flags;
            lock (ctx.S.Lock) flags = new List<string>(ctx.S.AntiForensics);

            if (flags.Count == 0)
            {
                ctx.Add(Sev.Info, "Явных признаков зачистки нет",
                    "Артефакты Windows на месте, журналы не чистились, Prefetch и USN работают.");
                return;
            }

            Sev lvl = flags.Count >= 3 ? Sev.Critical : Sev.High;
            StringBuilder sb = new StringBuilder();
            foreach (string f in flags) sb.AppendLine("• " + f);

            ctx.Add(lvl, "Следы подчищали — " + flags.Count + " признак(ов)",
                "Каждый пункт по отдельности может быть совпадением, вместе — почти никогда:\r\n\r\n" + sb);
        }

        private void Installed(Ctx ctx)
        {
            string[] roots = {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };

            List<string> found = new List<string>();
            foreach (string r in roots)
            {
                foreach (RegistryHive hive in new RegistryHive[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                {
                    RegistryKey k = Util.Open(hive, r);
                    if (k == null) continue;
                    using (k)
                    {
                        foreach (string sub in k.GetSubKeyNames())
                        {
                            RegistryKey p = null;
                            try { p = k.OpenSubKey(sub, false); }
                            catch { }
                            if (p == null) continue;
                            using (p)
                            {
                                string name = Util.Str(p, "DisplayName");
                                if (string.IsNullOrEmpty(name)) continue;
                                string date = Util.Str(p, "InstallDate");

                                List<Hit> hits = Sig.Scan(name);
                                if (hits.Count == 0) continue;
                                Sev lvl = Sev.Info;
                                foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                                if (lvl < Sev.Medium) continue;

                                string entry = name + (string.IsNullOrEmpty(date) ? "" : " (установлено " + date + ")");
                                if (found.Contains(entry)) continue;
                                found.Add(entry);

                                ctx.Add(lvl, "Установлена программа: " + name,
                                    "Совпадения: " + Sig.Words(hits) +
                                    (string.IsNullOrEmpty(date) ? "" : "\r\nДата установки: " + date));
                                if (lvl >= Sev.High) ctx.S.Flag("Установлен чистильщик/инструмент: " + name);
                            }
                        }
                    }
                }
            }
        }

        private void RegistryTweaks(Ctx ctx)
        {
            RegistryKey k = Util.Open(RegistryHive.LocalMachine,
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer");
            if (k != null)
                using (k)
                {
                    if (Util.Int(k, "ClearRecentDocsOnExit", 0) == 1)
                    {
                        ctx.Add(Sev.High, "Список недавних файлов очищается при выходе",
                            "ClearRecentDocsOnExit = 1 — Windows настроена так, чтобы не хранить историю открытых файлов.");
                        ctx.S.Flag("Включена авто-очистка недавних документов");
                    }
                }

            RegistryKey a = Util.Open(RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            if (a != null)
                using (a)
                {
                    if (Util.Int(a, "Start_TrackDocs", 1) == 0)
                        ctx.Add(Sev.Medium, "Отключено отслеживание открытых документов",
                            "Start_TrackDocs = 0 — история недавних файлов не ведётся.");
                    if (Util.Int(a, "Start_TrackProgs", 1) == 0)
                    {
                        ctx.Add(Sev.High, "Отключено отслеживание запускаемых программ",
                            "Start_TrackProgs = 0 — UserAssist перестаёт писать, какие программы запускались.");
                        ctx.S.Flag("Отключён учёт запускаемых программ (Start_TrackProgs)");
                    }
                }

            RegistryKey sr = Util.Open(RegistryHive.LocalMachine,
                @"SYSTEM\CurrentControlSet\Control\FileSystem");
            if (sr != null)
                using (sr)
                {
                    if (Util.Int(sr, "NtfsDisableLastAccessUpdate", 1) == 0)
                        ctx.Add(Sev.Info, "Учёт времени доступа к файлам включён",
                            "NtfsDisableLastAccessUpdate = 0 — это в нашу пользу, времена доступа достоверны.");
                }
        }
    }
}
