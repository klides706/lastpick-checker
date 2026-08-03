using System;
using System.IO;

namespace LastPickChecker
{
    /// <summary>
    /// Консольный прогон всех проверок без интерфейса — для отладки при доработке чеков.
    /// Собирается отдельно, см. tools\selftest.bat.
    /// </summary>
    public static class SelfTest
    {
        public static void Main(string[] args)
        {
            Session s = new Session();
            s.IsAdmin = Util.IsAdmin();
            s.Nick = args.Length > 0 ? args[0] : "selftest";
            s.Code = "SELFTEST";
            s.Started = DateTime.Now;
            s.OutDir = Path.Combine(Path.GetTempPath(), "lpchecker-selftest");
            Directory.CreateDirectory(s.OutDir);

            Console.WriteLine("Права администратора: " + (s.IsAdmin ? "ДА" : "НЕТ (часть проверок пропустится)"));
            Console.WriteLine("Папка отчёта: " + s.OutDir);
            Console.WriteLine();

            App.RunAll(s, delegate (int i, int total, string name)
            {
                Console.WriteLine("[" + i + "/" + total + "] " + name);
            }, null);

            Console.WriteLine();
            foreach (CheckResult r in s.Results)
            {
                string state = r.Skipped ? "ПРОПУЩЕНО" : (string.IsNullOrEmpty(r.Error) ? "ok" : "ОШИБКА: " + r.Error);
                Console.WriteLine(r.Name.PadRight(46).Substring(0, 46) + " " +
                    r.ElapsedMs.ToString().PadLeft(6) + " мс  " +
                    r.Findings.Count.ToString().PadLeft(4) + " зап.  " +
                    Report.SevName(r.Worst()).PadRight(14) + state);
            }

            Console.WriteLine();
            Console.WriteLine("Критично: " + s.Count(Sev.Critical) +
                "  Опасно: " + s.Count(Sev.High) +
                "  Подозрительно: " + s.Count(Sev.Medium) +
                "  Мелочи: " + s.Count(Sev.Low) +
                "  Инфо: " + s.Count(Sev.Info));

            string html = Report.WriteHtml(s);
            string json = Report.WriteJson(s);
            Console.WriteLine("HTML: " + html + " (" + Util.HumanSize(Util.SizeOf(html)) + ")");
            Console.WriteLine("JSON: " + json + " (" + Util.HumanSize(Util.SizeOf(json)) + ")");
        }
    }
}
