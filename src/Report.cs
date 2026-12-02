using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace LastPickChecker
{
    public static class Report
    {
        public static string SevName(Sev s)
        {
            switch (s)
            {
                case Sev.Critical: return "Критично";
                case Sev.High: return "Опасно";
                case Sev.Medium: return "Подозрительно";
                case Sev.Low: return "Мелочь";
                default: return "Инфо";
            }
        }

        private static string SevClass(Sev s)
        {
            switch (s)
            {
                case Sev.Critical: return "crit";
                case Sev.High: return "high";
                case Sev.Medium: return "med";
                case Sev.Low: return "low";
                default: return "info";
            }
        }

        // ---------------- HTML ----------------

        public static string WriteHtml(Session s)
        {
            string path = Path.Combine(s.OutDir, "otchet.html");
            StringBuilder h = new StringBuilder();

            h.Append("<!doctype html><html lang=\"ru\"><head><meta charset=\"utf-8\">");
            h.Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
            h.Append("<title>Отчёт проверки — ").Append(Esc(s.Nick)).Append("</title>");
            h.Append("<style>").Append(Css()).Append("</style></head><body>");

            h.Append("<header><div class=\"wrap\">");
            h.Append("<div class=\"brand\">LastPick · проверка ПК</div>");
            h.Append("<h1>").Append(Esc(string.IsNullOrEmpty(s.Nick) ? "Без ника" : s.Nick)).Append("</h1>");
            h.Append("<div class=\"meta\">");
            h.Append("<span>Код проверки: <b>").Append(Esc(string.IsNullOrEmpty(s.Code) ? "—" : s.Code)).Append("</b></span>");
            h.Append("<span>Начало: ").Append(Esc(Util.Time(s.Started))).Append("</span>");
            h.Append("<span>ПК: ").Append(Esc(Environment.MachineName)).Append(" / ").Append(Esc(Environment.UserName)).Append("</span>");
            h.Append("<span>Права: ").Append(s.IsAdmin ? "администратор" : "обычные (часть проверок пропущена)").Append("</span>");
            h.Append("</div></div></header>");

            // Итог
            h.Append("<div class=\"wrap\">");
            h.Append("<section class=\"verdict ").Append(SevClass(s.Worst())).Append("\">");
            h.Append("<div class=\"vtitle\">").Append(Verdict(s)).Append("</div>");
            h.Append("<div class=\"counts\">");
            AppendCount(h, "crit", "Критично", s.Count(Sev.Critical));
            AppendCount(h, "high", "Опасно", s.Count(Sev.High));
            AppendCount(h, "med", "Подозрительно", s.Count(Sev.Medium));
            AppendCount(h, "low", "Мелочи", s.Count(Sev.Low));
            AppendCount(h, "info", "Справочно", s.Count(Sev.Info));
            h.Append("</div></section>");

            // Топ находок
            List<Finding> top = new List<Finding>();
            foreach (CheckResult r in s.Results)
                foreach (Finding f in r.Findings)
                    if (f.Level >= Sev.High) top.Add(f);
            top.Sort(delegate (Finding a, Finding b) { return b.Level.CompareTo(a.Level); });

            if (top.Count > 0)
            {
                h.Append("<h2>Главное</h2><div class=\"cards\">");
                int n = 0;
                foreach (Finding f in top)
                {
                    if (n++ >= 25) break;
                    h.Append("<div class=\"card ").Append(SevClass(f.Level)).Append("\">");
                    h.Append("<div class=\"badge\">").Append(SevName(f.Level)).Append("</div>");
                    h.Append("<div class=\"ct\">").Append(Esc(f.Title)).Append("</div>");
                    h.Append("<pre>").Append(Esc(f.Detail)).Append("</pre></div>");
                }
                h.Append("</div>");
            }

            // Скриншоты
            if (s.Screenshots.Count > 0)
            {
                h.Append("<h2>Экран на момент проверки</h2><div class=\"shots\">");
                foreach (string f in s.Screenshots)
                    h.Append("<a href=\"").Append(Esc(Path.GetFileName(f))).Append("\" target=\"_blank\">")
                     .Append("<img src=\"").Append(Esc(Path.GetFileName(f))).Append("\" alt=\"экран\"></a>");
                h.Append("</div>");
            }

            // Полный разбор
            h.Append("<h2>Все проверки</h2>");
            string lastCat = null;
            foreach (CheckResult r in s.Results)
            {
                if (r.Category != lastCat)
                {
                    lastCat = r.Category;
                    h.Append("<h3 class=\"cat\">").Append(Esc(lastCat)).Append("</h3>");
                }

                h.Append("<details class=\"chk ").Append(SevClass(r.Worst())).Append("\"");
                if (r.Worst() >= Sev.High) h.Append(" open");
                h.Append("><summary>");
                h.Append("<span class=\"dot\"></span>");
                h.Append("<span class=\"cname\">").Append(Esc(r.Name)).Append("</span>");
                if (r.Skipped) h.Append("<span class=\"skip\">пропущено</span>");
                else if (!string.IsNullOrEmpty(r.Error)) h.Append("<span class=\"err\">ошибка</span>");
                else h.Append("<span class=\"num\">").Append(r.Findings.Count).Append(" зап. · ")
                      .Append(r.ElapsedMs).Append(" мс</span>");
                h.Append("</summary>");

                if (r.Skipped)
                    h.Append("<p class=\"note\">").Append(Esc(r.SkipReason)).Append("</p>");
                if (!string.IsNullOrEmpty(r.Error))
                    h.Append("<p class=\"note err\">").Append(Esc(r.Error)).Append("</p>");

                List<Finding> sorted = new List<Finding>(r.Findings);
                sorted.Sort(delegate (Finding a, Finding b) { return b.Level.CompareTo(a.Level); });

                foreach (Finding f in sorted)
                {
                    h.Append("<div class=\"f ").Append(SevClass(f.Level)).Append("\">");
                    h.Append("<div class=\"ft\"><span class=\"badge\">").Append(SevName(f.Level)).Append("</span>");
                    h.Append(Esc(f.Title));
                    if (f.When.HasValue && f.When.Value != DateTime.MinValue)
                        h.Append("<span class=\"when\">").Append(Esc(Util.Time(f.When.Value))).Append("</span>");
                    h.Append("</div>");
                    if (!string.IsNullOrEmpty(f.Detail))
                        h.Append("<pre>").Append(Esc(f.Detail)).Append("</pre>");
                    h.Append("</div>");
                }
                h.Append("</details>");
            }

            h.Append("<footer>Отчёт сформирован программой LastPick Checker ").Append(App.Version)
             .Append(" · ").Append(Esc(Util.Time(DateTime.Now)))
             .Append("<br>Отчёт — не приговор: решение принимает модератор, глядя на совокупность признаков.</footer>");
            h.Append("</div></body></html>");

            File.WriteAllText(path, h.ToString(), new UTF8Encoding(true));
            return path;
        }

        private static void AppendCount(StringBuilder h, string cls, string label, int n)
        {
            h.Append("<div class=\"c ").Append(cls).Append(n == 0 ? " zero" : "").Append("\">");
            h.Append("<b>").Append(n).Append("</b><span>").Append(label).Append("</span></div>");
        }

        private static string Verdict(Session s)
        {
            switch (s.Worst())
            {
                case Sev.Critical: return "Найдены критические признаки — нужен разбор модератором";
                case Sev.High: return "Есть опасные находки — требуется объяснение игрока";
                case Sev.Medium: return "Есть подозрительные записи — посмотрите детали";
                case Sev.Low: return "Ничего серьёзного, только мелочи";
                default: return "Чисто: явных признаков не найдено";
            }
        }

        private static string Css()
        {
            return
            "*{box-sizing:border-box}body{margin:0;background:#0d0f14;color:#e6e8ee;font:15px/1.55 'Segoe UI',system-ui,sans-serif}" +
            ".wrap{max-width:1100px;margin:0 auto;padding:0 20px}" +
            "header{background:linear-gradient(180deg,#161a24,#0d0f14);border-bottom:2px solid #ff6a00;padding:28px 0 22px}" +
            ".brand{color:#ff8a1f;font-weight:600;font-size:13px;letter-spacing:.08em;text-transform:uppercase}" +
            "h1{margin:6px 0 12px;font-size:30px}" +
            ".meta{display:flex;flex-wrap:wrap;gap:8px 20px;color:#98a2b8;font-size:13px}" +
            "h2{margin:34px 0 14px;font-size:20px}h3.cat{margin:28px 0 10px;font-size:14px;color:#7c8aa5;text-transform:uppercase;letter-spacing:.06em}" +
            ".verdict{margin-top:22px;padding:18px 20px;border-radius:14px;border:1px solid #232838;background:#141824}" +
            ".verdict.crit{border-color:#5c1f28;background:#1d1013}.verdict.high{border-color:#5c3a1f;background:#1d1610}" +
            ".verdict.med{border-color:#5c521f;background:#1c1a10}.verdict.low,.verdict.info{border-color:#1f4a3a;background:#101a16}" +
            ".vtitle{font-size:19px;font-weight:600}" +
            ".counts{display:flex;flex-wrap:wrap;gap:10px;margin-top:14px}" +
            ".c{background:#0f1219;border:1px solid #232838;border-radius:10px;padding:8px 14px;min-width:110px}" +
            ".c b{display:block;font-size:22px}.c span{font-size:12px;color:#98a2b8}.c.zero{opacity:.45}" +
            ".c.crit b{color:#ff6b81}.c.high b{color:#ffa552}.c.med b{color:#ffe066}.c.low b{color:#8fd6ff}.c.info b{color:#8b93a7}" +
            ".cards{display:grid;grid-template-columns:repeat(auto-fill,minmax(320px,1fr));gap:12px}" +
            ".card{border:1px solid #232838;border-radius:12px;padding:12px 14px;background:#12151e;overflow:hidden}" +
            ".card.crit{border-color:#5c1f28}.card.high{border-color:#5c3a1f}" +
            ".ct{font-weight:600;margin:6px 0 8px;word-break:break-word}" +
            ".badge{display:inline-block;font-size:11px;padding:2px 8px;border-radius:20px;background:#232838;color:#c9d1e2;margin-right:8px}" +
            ".crit>.badge,.crit .badge{background:#5c1f28;color:#ffd7dd}.high>.badge,.high .badge{background:#5c3a1f;color:#ffe4c9}" +
            ".med .badge{background:#4d451a;color:#fff3c4}.low .badge{background:#1b3a4d;color:#cfeaff}" +
            "pre{white-space:pre-wrap;word-break:break-word;margin:6px 0 0;font:12.5px/1.5 Consolas,monospace;color:#b9c2d4;max-height:340px;overflow:auto}" +
            "details.chk{border:1px solid #232838;border-radius:12px;margin:8px 0;background:#11141c}" +
            "details.chk summary{cursor:pointer;padding:11px 14px;display:flex;align-items:center;gap:10px;list-style:none}" +
            "details.chk summary::-webkit-details-marker{display:none}" +
            ".dot{width:9px;height:9px;border-radius:50%;background:#3a4258;flex:none}" +
            ".chk.crit .dot{background:#ff6b81}.chk.high .dot{background:#ffa552}.chk.med .dot{background:#ffe066}" +
            ".chk.low .dot{background:#8fd6ff}.chk.info .dot{background:#3a4258}" +
            ".cname{flex:1;font-weight:600}.num,.skip,.err{font-size:12px;color:#7c8aa5}.err{color:#ff9e9e}" +
            ".f{border-top:1px solid #1b1f2b;padding:10px 14px}" +
            ".ft{font-weight:600;font-size:14px;word-break:break-word}" +
            ".when{float:right;font-weight:400;font-size:12px;color:#7c8aa5}" +
            ".note{padding:10px 14px;color:#98a2b8;margin:0}" +
            ".shots{display:grid;grid-template-columns:repeat(auto-fill,minmax(300px,1fr));gap:12px}" +
            ".shots img{width:100%;border:1px solid #232838;border-radius:10px;display:block}" +
            "footer{margin:40px 0 30px;padding-top:18px;border-top:1px solid #232838;color:#7c8aa5;font-size:12.5px}";
        }

        private static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        // ---------------- JSON ----------------

        public static string WriteJson(Session s)
        {
            string path = Path.Combine(s.OutDir, "otchet.json");
            File.WriteAllText(path, BuildJson(s), new UTF8Encoding(false));
            return path;
        }

        public static string BuildJson(Session s)
        {
            StringBuilder j = new StringBuilder();
            j.Append("{");
            J(j, "version", App.Version); j.Append(",");
            J(j, "nick", s.Nick); j.Append(",");
            J(j, "code", s.Code); j.Append(",");
            J(j, "machine", Environment.MachineName); j.Append(",");
            J(j, "user", Environment.UserName); j.Append(",");
            J(j, "started", s.Started.ToString("s", CultureInfo.InvariantCulture)); j.Append(",");
            J(j, "os_install", s.OsInstall.ToString("s", CultureInfo.InvariantCulture)); j.Append(",");
            j.Append("\"admin\":").Append(s.IsAdmin ? "true" : "false").Append(",");
            j.Append("\"worst\":").Append((int)s.Worst()).Append(",");
            j.Append("\"counts\":{\"critical\":").Append(s.Count(Sev.Critical))
             .Append(",\"high\":").Append(s.Count(Sev.High))
             .Append(",\"medium\":").Append(s.Count(Sev.Medium))
             .Append(",\"low\":").Append(s.Count(Sev.Low))
             .Append(",\"info\":").Append(s.Count(Sev.Info)).Append("},");

            j.Append("\"flags\":[");
            for (int i = 0; i < s.AntiForensics.Count; i++)
            {
                if (i > 0) j.Append(",");
                j.Append(Q(s.AntiForensics[i]));
            }
            j.Append("],");

            j.Append("\"checks\":[");
            for (int i = 0; i < s.Results.Count; i++)
            {
                CheckResult r = s.Results[i];
                if (i > 0) j.Append(",");
                j.Append("{");
                J(j, "name", r.Name); j.Append(",");
                J(j, "category", r.Category); j.Append(",");
                j.Append("\"skipped\":").Append(r.Skipped ? "true" : "false").Append(",");
                J(j, "skip_reason", r.SkipReason); j.Append(",");
                J(j, "error", r.Error); j.Append(",");
                j.Append("\"ms\":").Append(r.ElapsedMs).Append(",");
                j.Append("\"findings\":[");
                for (int k = 0; k < r.Findings.Count; k++)
                {
                    Finding f = r.Findings[k];
                    if (k > 0) j.Append(",");
                    j.Append("{\"level\":").Append((int)f.Level).Append(",");
                    J(j, "level_name", SevName(f.Level)); j.Append(",");
                    J(j, "title", f.Title); j.Append(",");
                    J(j, "detail", f.Detail); j.Append(",");
                    J(j, "when", f.When.HasValue && f.When.Value != DateTime.MinValue
                        ? f.When.Value.ToString("s", CultureInfo.InvariantCulture) : "");
                    j.Append("}");
                }
                j.Append("]}");
            }
            j.Append("]}");
            return j.ToString();
        }

        private static void J(StringBuilder j, string key, string val)
        {
            j.Append(Q(key)).Append(":").Append(Q(val));
        }

        private static string Q(string s)
        {
            if (s == null) s = "";
            StringBuilder b = new StringBuilder(s.Length + 8);
            b.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': b.Append("\\\""); break;
                    case '\\': b.Append("\\\\"); break;
                    case '\n': b.Append("\\n"); break;
                    case '\r': b.Append("\\r"); break;
                    case '\t': b.Append("\\t"); break;
                    default:
                        if (c < 32) b.Append("\\u").Append(((int)c).ToString("x4"));
                        else b.Append(c);
                        break;
                }
            }
            b.Append('"');
            return b.ToString();
        }
    }
}
