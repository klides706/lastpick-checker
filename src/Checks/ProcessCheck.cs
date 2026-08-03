using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Text;

namespace LastPickChecker
{
    /// <summary>Что работает прямо сейчас: процессы, их подписи, командные строки, модули внутри Java.</summary>
    public class ProcessCheck : ICheck
    {
        public string Name { get { return "Запущенные процессы"; } }
        public string Category { get { return "Сейчас в системе"; } }
        public bool NeedsAdmin { get { return false; } }
        public bool NeedsUiThread { get { return false; } }

        public void Run(Ctx ctx)
        {
            List<ManagementObject> procs = Util.Wmi("SELECT ProcessId, Name, ExecutablePath, CommandLine, CreationDate, ParentProcessId FROM Win32_Process");
            int total = 0, flagged = 0, unsigned = 0;
            List<int> javaPids = new List<int>();

            // Подписи всех exe — одним заходом
            List<string> exePaths = new List<string>();
            foreach (ManagementObject p in procs) exePaths.Add(Util.Prop(p, "ExecutablePath"));
            ctx.Say("проверка подписей процессов (" + exePaths.Count + ")");
            Util.WarmTrust(exePaths);

            foreach (ManagementObject p in procs)
            {
                total++;
                string name = Util.Prop(p, "Name");
                string path = Util.Prop(p, "ExecutablePath");
                string cmd = Util.Prop(p, "CommandLine");
                DateTime start = Util.WmiDate(Util.Prop(p, "CreationDate"));
                int pid = 0;
                int.TryParse(Util.Prop(p, "ProcessId"), out pid);

                string low = name.ToLowerInvariant();
                if (low == "java.exe" || low == "javaw.exe" || low == "javaws.exe") javaPids.Add(pid);

                List<Hit> hits = Sig.Scan(name);
                hits.AddRange(Sig.Scan(path));
                hits.AddRange(Sig.Scan(cmd));

                bool ghost = !string.IsNullOrEmpty(path) && !File.Exists(path);
                bool sysPath = !string.IsNullOrEmpty(path) &&
                    (path.StartsWith(Util.Env("SystemRoot"), StringComparison.OrdinalIgnoreCase) ||
                     path.StartsWith(Util.Env("ProgramFiles"), StringComparison.OrdinalIgnoreCase) ||
                     path.StartsWith(Util.Env("ProgramFiles(x86)"), StringComparison.OrdinalIgnoreCase));

                bool noSig = !string.IsNullOrEmpty(path) && !ghost && !sysPath && !Util.IsTrusted(path);
                if (noSig) unsigned++;

                Sev lvl = Sev.Info;
                foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;

                string note = "";
                if (hits.Count > 0) note += "Совпадения: " + Sig.Words(hits) + "\r\n";
                if (ghost)
                {
                    note += "ФАЙЛ ПРОЦЕССА УДАЛЁН С ДИСКА, а процесс ещё работает — так прячут читы.\r\n";
                    if (lvl < Sev.Critical) lvl = Sev.Critical;
                }
                if (noSig && Sig.IsShadyLocation(path))
                {
                    note += "Без цифровой подписи, запущен из временной папки/Загрузок.\r\n";
                    if (lvl < Sev.Medium) lvl = Sev.Medium;
                }
                else if (noSig)
                {
                    note += "Без цифровой подписи.\r\n";
                    if (lvl < Sev.Low) lvl = Sev.Low;
                }

                if (lvl <= Sev.Info) continue;

                flagged++;
                string why = hits.Count > 0 ? "совпадение с базой читов"
                    : ghost ? "ФАЙЛА НЕТ НА ДИСКЕ"
                    : noSig ? "без цифровой подписи" : "";
                ctx.Add(lvl, name + " (PID " + pid + ")" + (why.Length > 0 ? " — " + why : ""),
                    "Путь: " + (string.IsNullOrEmpty(path) ? "(недоступен)" : path) +
                    "\r\nПодпись: " + Util.SignatureInfo(path) +
                    "\r\nЗапущен: " + Util.Time(start) +
                    "\r\nКоманда: " + Util.Trunc(cmd, 400) +
                    "\r\n" + note.Trim());
            }

            // Java-процессы разбираем отдельно и подробно
            foreach (int pid in javaPids) InspectJava(ctx, pid);

            ctx.Add(Sev.Info, "Сводка процессов",
                "Всего процессов: " + total + "\r\nПомечено: " + flagged +
                "\r\nБез подписи вне системных папок: " + unsigned +
                "\r\nПроцессов Java: " + javaPids.Count);

            Windows(ctx);
        }

        private void InspectJava(Ctx ctx, int pid)
        {
            string cmd = "";
            List<ManagementObject> one = Util.Wmi("SELECT CommandLine FROM Win32_Process WHERE ProcessId = " + pid);
            if (one.Count > 0) cmd = Util.Prop(one[0], "CommandLine");

            // Это вообще игра? Агент в IDE или сборщике — нормальное явление, в игре — нет.
            string lower = cmd.ToLowerInvariant();
            bool isGame = lower.Contains("minecraft") || lower.Contains("lastpick")
                       || lower.Contains("net.fabricmc") || lower.Contains("net.minecraftforge")
                       || lower.Contains("cpw.mods") || lower.Contains("org.prismlauncher");

            string[] bad = { "-javaagent", "-agentlib", "-agentpath", "-xbootclasspath", "-noverify" };
            foreach (string b in bad)
            {
                int i = lower.IndexOf(b, StringComparison.Ordinal);
                if (i < 0) continue;

                // jdwp/jre-агенты вне игры (IDE, сборка) не тянут на критику
                bool debugger = lower.IndexOf("jdwp", StringComparison.Ordinal) >= 0;
                Sev lvl = isGame ? Sev.Critical : (debugger ? Sev.Low : Sev.Medium);

                ctx.Add(lvl, "Java запущена с аргументом " + b + " (PID " + pid + ")",
                    (isGame
                        ? "Это процесс Minecraft. Такой аргумент подключает к игре сторонний код на уровне JVM — стандартный способ инжекта чита."
                        : "Процесс не похож на Minecraft (вероятно, среда разработки или сборщик) — сам по себе аргумент здесь обычен, но проверьте, что это.") +
                    "\r\nФрагмент: " + Util.Trunc(cmd.Substring(Math.Max(0, i - 40)), 300));
            }

            // Левые .jar в classpath
            foreach (string tok in cmd.Split(new char[] { ' ', ';', '"' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!tok.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) continue;
                List<Hit> hits = Sig.Scan(tok);
                if (hits.Count == 0) continue;
                Sev lvl = Sev.Info;
                foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                ctx.Add(lvl, "Подозрительный jar в командной строке Java",
                    "Файл: " + tok + "\r\nСовпадения: " + Sig.Words(hits));
            }

            // DLL внутри процесса
            try
            {
                Process p = Process.GetProcessById(pid);

                List<string> modPaths = new List<string>();
                foreach (ProcessModule mm in p.Modules)
                {
                    try { modPaths.Add(mm.FileName); }
                    catch { }
                }
                Util.WarmTrust(modPaths);

                int mods = 0, flagged = 0;
                foreach (ProcessModule m in p.Modules)
                {
                    mods++;
                    string mp = "";
                    try { mp = m.FileName; }
                    catch { continue; }

                    List<Hit> hits = Sig.Scan(mp);
                    bool sys = mp.StartsWith(Util.Env("SystemRoot"), StringComparison.OrdinalIgnoreCase);
                    bool javaish = mp.IndexOf("\\jre", StringComparison.OrdinalIgnoreCase) >= 0
                                || mp.IndexOf("\\jdk", StringComparison.OrdinalIgnoreCase) >= 0
                                || mp.IndexOf("\\java", StringComparison.OrdinalIgnoreCase) >= 0
                                || mp.IndexOf(".minecraft", StringComparison.OrdinalIgnoreCase) >= 0
                                || mp.IndexOf("\\runtime", StringComparison.OrdinalIgnoreCase) >= 0;

                    bool suspicious = hits.Count > 0 || (!sys && !javaish && !Util.IsTrusted(mp));
                    if (!suspicious) continue;

                    Sev lvl = hits.Count > 0 ? Sev.Critical : Sev.Medium;
                    foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;

                    flagged++;
                    ctx.Add(lvl, "Модуль в процессе Java: " + Path.GetFileName(mp),
                        "Полный путь: " + mp +
                        "\r\nПодпись: " + Util.SignatureInfo(mp) +
                        "\r\nSHA-256: " + Util.Sha256(mp) +
                        (hits.Count > 0 ? "\r\nСовпадения: " + Sig.Words(hits) : "") +
                        "\r\nЧужая DLL внутри процесса игры — признак инжекта.");
                    if (flagged > 40) break;
                }
                ctx.Add(Sev.Info, "Модули процесса Java (PID " + pid + ")",
                    "Загружено модулей: " + mods + "\r\nПомечено: " + flagged +
                    "\r\nКоманда запуска: " + Util.Trunc(cmd, 600));
            }
            catch (Exception e)
            {
                ctx.Add(Sev.Low, "Не удалось прочитать модули Java (PID " + pid + ")", e.Message);
            }
        }

        private void Windows(Ctx ctx)
        {
            List<string> titles = new List<string>();
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                try
                {
                    if (!Native.IsWindowVisible(h)) return true;
                    int len = Native.GetWindowTextLengthW(h);
                    if (len <= 0) return true;
                    StringBuilder sb = new StringBuilder(len + 2);
                    Native.GetWindowTextW(h, sb, sb.Capacity);
                    string t = sb.ToString().Trim();
                    if (t.Length == 0) return true;

                    uint pid;
                    Native.GetWindowThreadProcessId(h, out pid);
                    string pname = "";
                    try { pname = Process.GetProcessById((int)pid).ProcessName; }
                    catch { }

                    titles.Add(t + "   [" + pname + ", PID " + pid + "]");
                }
                catch { }
                return true;
            }, IntPtr.Zero);

            foreach (string t in titles)
            {
                List<Hit> hits = Sig.Scan(t);
                if (hits.Count == 0) continue;
                Sev lvl = Sev.Info;
                foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                ctx.Add(lvl, "Открыто окно: " + Util.Trunc(t, 110),
                    "Совпадения: " + Sig.Words(hits));
            }

            ctx.Add(Sev.Info, "Открытые окна (" + titles.Count + ")",
                string.Join("\r\n", titles.ToArray()));
        }
    }

    /// <summary>Сетевые соединения: куда стучится игра и что ещё висит в сети.</summary>
    public class NetworkCheck : ICheck
    {
        public string Name { get { return "Сетевые соединения"; } }
        public string Category { get { return "Сейчас в системе"; } }
        public bool NeedsAdmin { get { return false; } }
        public bool NeedsUiThread { get { return false; } }

        public void Run(Ctx ctx)
        {
            string outp = Util.PowerShell(
                "Get-NetTCPConnection -State Established -ErrorAction SilentlyContinue | ForEach-Object { " +
                "$n = (Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue).ProcessName; " +
                "$_.RemoteAddress + ':' + $_.RemotePort + ' <- ' + $n + ' [pid ' + $_.OwningProcess + ']' }", 20000);

            if (string.IsNullOrEmpty(outp))
            {
                ctx.Add(Sev.Info, "Соединения не получены", "Get-NetTCPConnection ничего не вернул.");
                return;
            }

            List<string> lines = new List<string>();
            HashSet<string> uniq = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string l in outp.Split('\n'))
            {
                string s = l.Trim();
                if (s.Length == 0) continue;
                lines.Add(s);

                // Один и тот же процесс держит десятки соединений — в находки пускаем по одному на «процесс + хост»
                string key = s;
                int arrow = s.IndexOf(" <- ", StringComparison.Ordinal);
                if (arrow > 0)
                {
                    string host = s.Substring(0, arrow);
                    int colon = host.LastIndexOf(':');
                    if (colon > 0) host = host.Substring(0, colon);
                    string owner = s.Substring(arrow + 4);
                    int br = owner.IndexOf(" [pid", StringComparison.Ordinal);
                    if (br > 0) owner = owner.Substring(0, br);
                    key = owner + "|" + host;
                }
                if (!uniq.Add(key)) continue;

                List<Hit> hits = Sig.Scan(s);
                if (hits.Count == 0) continue;
                Sev lvl = Sig.Worst(hits);
                if (lvl < Sev.Medium) continue;
                ctx.Add(lvl, "Соединение: " + Util.Trunc(s, 110), "Совпадения: " + Sig.Words(hits));
            }

            ctx.Add(Sev.Info, "Активные TCP-соединения (" + lines.Count + ")",
                string.Join("\r\n", lines.ToArray()));

            // Hosts — им подменяют домены авторизации
            try
            {
                string hosts = Path.Combine(Util.Env("SystemRoot"), @"System32\drivers\etc\hosts");
                if (File.Exists(hosts))
                {
                    List<string> bad = new List<string>();
                    foreach (string raw in File.ReadAllLines(hosts))
                    {
                        string l = raw.Trim();
                        if (l.Length == 0 || l.StartsWith("#", StringComparison.Ordinal)) continue;
                        bad.Add(l);
                    }
                    if (bad.Count > 0)
                    {
                        bool mc = false;
                        foreach (string l in bad)
                        {
                            string x = l.ToLowerInvariant();
                            if (x.Contains("mojang") || x.Contains("minecraft") || x.Contains("lastpick")) mc = true;
                        }
                        ctx.Add(mc ? Sev.High : Sev.Low, "В файле hosts есть записи (" + bad.Count + ")",
                            (mc ? "Есть строки про Minecraft/Mojang/LastPick — так подменяют серверы авторизации.\r\n" : "") +
                            string.Join("\r\n", bad.ToArray()));
                    }
                }
            }
            catch { }
        }
    }
}
