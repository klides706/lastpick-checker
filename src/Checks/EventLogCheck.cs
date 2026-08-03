using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using Microsoft.Win32;

namespace LastPickChecker
{
    /// <summary>Журналы Windows: очистка логов, детекты Defender, подозрительный PowerShell.</summary>
    public class EventLogCheck : ICheck
    {
        public string Name { get { return "Журналы событий Windows"; } }
        public string Category { get { return "Система"; } }
        public bool NeedsAdmin { get { return true; } }
        public bool NeedsUiThread { get { return false; } }

        private const int Days = 45;

        public void Run(Ctx ctx)
        {
            // Очистка журналов
            int cleared = 0;
            cleared += Read(ctx, "Security", "*[System[(EventID=1102)]]", 20, Sev.Critical,
                "Журнал безопасности ОЧИЩЕН", "Кто-то вручную стёр журнал аудита. Штатных причин делать это у игрока нет.");
            cleared += Read(ctx, "System", "*[System[(EventID=104)]]", 20, Sev.High,
                "Журнал событий очищен", "Событие 104 — очистка одного из журналов Windows.");
            if (cleared > 0) ctx.S.Flag("Журналы Windows очищались (" + cleared + " раз)");

            // Windows Defender
            Read(ctx, "Microsoft-Windows-Windows Defender/Operational",
                "*[System[(EventID=1116 or EventID=1117)]]", 40, Sev.High,
                "Defender нашёл угрозу", "Антивирус зафиксировал вредоносный/нежелательный файл. Смотри путь и имя угрозы.");

            Read(ctx, "Microsoft-Windows-Windows Defender/Operational",
                "*[System[(EventID=5007)]]", 40, Sev.Medium,
                "Изменена настройка Defender", "Событие 5007 — правка конфигурации. Чаще всего так добавляют папку в исключения.");

            Read(ctx, "Microsoft-Windows-Windows Defender/Operational",
                "*[System[(EventID=5001 or EventID=5010 or EventID=5012)]]", 20, Sev.High,
                "Защита Defender отключалась", "Отключение реального времени / сканирования файлов.");

            // PowerShell
            Read(ctx, "Microsoft-Windows-PowerShell/Operational",
                "*[System[(EventID=4104)]]", 60, Sev.Low,
                "Выполнялся скрипт PowerShell", "Блок кода PowerShell. Интересно, если там очистка журналов или usn deletejournal.");

            // Запуски процессов (если включён аудит)
            int procs = Read(ctx, "Security", "*[System[(EventID=4688)]]", 60, Sev.Low,
                "Запуск процесса (аудит)", "Событие создания процесса.");
            if (procs == 0)
                ctx.Add(Sev.Info, "Аудит запуска процессов выключен",
                    "События 4688 не пишутся (настройка Windows по умолчанию) — это не нарушение, просто источник недоступен.");
        }

        private int Read(Ctx ctx, string log, string query, int max, Sev baseLevel, string title, string hint)
        {
            int n = 0;
            try
            {
                EventLogQuery q = new EventLogQuery(log, PathType.LogName, query);
                q.ReverseDirection = true;
                q.TolerateQueryErrors = true;

                using (EventLogReader r = new EventLogReader(q))
                {
                    DateTime limit = DateTime.Now.AddDays(-Days);
                    for (EventRecord e = r.ReadEvent(); e != null; e = r.ReadEvent())
                    {
                        using (e)
                        {
                            DateTime when = e.TimeCreated.HasValue ? e.TimeCreated.Value : DateTime.MinValue;
                            if (when != DateTime.MinValue && when < limit) break;
                            if (n++ >= max) break;

                            string text = "";
                            try { text = e.FormatDescription(); }
                            catch { }
                            if (string.IsNullOrEmpty(text)) text = "(описание недоступно)";
                            text = text.Replace("\r\n\r\n", "\r\n").Trim();

                            Sev lvl = baseLevel;
                            List<Hit> hits = Sig.Scan(text);
                            foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;

                            // Мелкий шум PowerShell не тащим в отчёт без совпадений
                            if (baseLevel == Sev.Low && hits.Count == 0)
                            {
                                string t = text.ToLowerInvariant();
                                bool interesting = t.Contains("deletejournal") || t.Contains("clear-eventlog")
                                    || t.Contains("wevtutil") || t.Contains("remove-item") && t.Contains("prefetch")
                                    || t.Contains("add-mppreference") || t.Contains("set-mppreference")
                                    || t.Contains("disablerealtimemonitoring");
                                if (!interesting) continue;
                                lvl = Sev.High;
                            }

                            ctx.Add(lvl, title + " (" + e.Id + ")",
                                "Журнал: " + log + "\r\nВремя: " + Util.Time(when) + " (" + Util.Ago(when) + ")" +
                                "\r\n" + hint +
                                (hits.Count > 0 ? "\r\nСовпадения: " + Sig.Words(hits) : "") +
                                "\r\n---\r\n" + Util.Trunc(text, 700), when);
                        }
                    }
                }
            }
            catch (EventLogNotFoundException)
            {
                ctx.Add(Sev.Info, "Журнал недоступен: " + log, "Такого журнала нет в системе.");
            }
            catch (UnauthorizedAccessException)
            {
                ctx.Add(Sev.Medium, "Нет доступа к журналу: " + log, "Требуются права администратора.");
            }
            catch (Exception e)
            {
                ctx.Add(Sev.Info, "Журнал " + log + " не прочитан", e.Message);
            }
            return n;
        }
    }

    /// <summary>Windows Defender: исключения и состояние защиты.</summary>
    public class DefenderCheck : ICheck
    {
        public string Name { get { return "Windows Defender — исключения и защита"; } }
        public string Category { get { return "Система"; } }
        public bool NeedsAdmin { get { return true; } }
        public bool NeedsUiThread { get { return false; } }

        public void Run(Ctx ctx)
        {
            string ps = Util.PowerShell(
                "$p = Get-MpPreference; " +
                "'RT=' + (Get-MpComputerStatus).RealTimeProtectionEnabled; " +
                "$p.ExclusionPath | ForEach-Object { 'PATH=' + $_ }; " +
                "$p.ExclusionExtension | ForEach-Object { 'EXT=' + $_ }; " +
                "$p.ExclusionProcess | ForEach-Object { 'PROC=' + $_ }; " +
                "'TAMPER=' + (Get-MpComputerStatus).IsTamperProtected", 25000);

            int excl = 0;
            if (!string.IsNullOrEmpty(ps))
            {
                foreach (string raw in ps.Split('\n'))
                {
                    string line = raw.Trim();
                    if (line.Length == 0) continue;

                    if (line.StartsWith("RT=", StringComparison.Ordinal))
                    {
                        bool on = line.IndexOf("True", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!on)
                        {
                            ctx.Add(Sev.High, "Защита в реальном времени ВЫКЛЮЧЕНА",
                                "Windows Defender не проверяет файлы. Самый частый повод — чтобы не удалял чит.");
                            ctx.S.Flag("Defender: защита в реальном времени выключена");
                        }
                        else ctx.Add(Sev.Info, "Защита в реальном времени включена", "");
                        continue;
                    }

                    string kind = null, val = null;
                    if (line.StartsWith("PATH=", StringComparison.Ordinal)) { kind = "Папка/файл"; val = line.Substring(5); }
                    else if (line.StartsWith("EXT=", StringComparison.Ordinal)) { kind = "Расширение"; val = line.Substring(4); }
                    else if (line.StartsWith("PROC=", StringComparison.Ordinal)) { kind = "Процесс"; val = line.Substring(5); }
                    if (kind == null || string.IsNullOrEmpty(val)) continue;

                    excl++;
                    Sev lvl = Sev.High;
                    List<Hit> hits = Sig.Scan(val);
                    foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;

                    ctx.Add(lvl, "Исключение Defender: " + Util.Trunc(val, 100),
                        "Тип: " + kind +
                        "\r\nАнтивирус намеренно не проверяет этот объект. Для обычной игры исключения не нужны." +
                        (hits.Count > 0 ? "\r\nСовпадения: " + Sig.Words(hits) : ""));
                }
            }

            // Дубль из реестра — на случай, если Get-MpPreference недоступен
            string[] regs = {
                @"SOFTWARE\Microsoft\Windows Defender\Exclusions\Paths",
                @"SOFTWARE\Microsoft\Windows Defender\Exclusions\Extensions",
                @"SOFTWARE\Microsoft\Windows Defender\Exclusions\Processes",
                @"SOFTWARE\Policies\Microsoft\Windows Defender\Exclusions\Paths"
            };
            foreach (string r in regs)
            {
                RegistryKey k = Util.Open(RegistryHive.LocalMachine, r);
                if (k == null) continue;
                using (k)
                {
                    foreach (string n in k.GetValueNames())
                    {
                        excl++;
                        ctx.Add(Sev.High, "Исключение Defender (реестр): " + Util.Trunc(n, 100),
                            "Ветка: " + r);
                    }
                }
            }

            if (excl == 0)
                ctx.Add(Sev.Info, "Исключений Defender нет", "Список исключений антивируса пуст — это нормально.");
            else
                ctx.S.Flag("Defender: настроено исключений — " + excl);
        }
    }
}
