using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.Text;

namespace LastPickChecker
{
    /// <summary>
    /// ПАМЯТЬ ЗАПУЩЕННОГО MINECRAFT (02.12.2026).
    ///
    /// Всё остальное в чекере смотрит на диск и следы Windows. Но чит можно держать вне папки mods:
    /// вколоть в уже запущенную игру (инжектор, агент через Attach API), запустить из временной папки
    /// и удалить jar сразу после старта. Тогда на диске пусто — а в памяти игры остаются имена его классов
    /// (JVM хранит их как строки вида net/wurstclient/WurstClient) и названия модулей.
    ///
    /// Как ищем. Читаем память процесса java/javaw, который похож на Minecraft, только на чтение
    /// (PROCESS_VM_READ), блоками по 4 МБ, и прогоняем через автомат Ахо — Корасик по всем образцам
    /// сразу — один проход по байтам. Сначала маленькие области (там метаданные классов), огромную кучу —
    /// в последнюю очередь и в пределах бюджета. Ничего в игре не меняется.
    /// </summary>
    public class JavaMemoryCheck : ICheck
    {
        public string Name { get { return "Minecraft — память запущенной игры"; } }
        public string Category { get { return "Minecraft"; } }
        public bool NeedsAdmin { get { return false; } }
        public bool NeedsUiThread { get { return false; } }

        private const long BudgetBytes = 3L * 1024 * 1024 * 1024;
        private const int BudgetSeconds = 60;
        private const int Block = 4 * 1024 * 1024;

        private class Pat
        {
            public byte[] Bytes;
            public string Text;
            public McSig.Entry Entry;
            public int Count;
            public string Sample;
            /// <summary>Название модуля — только отдельным словом: «NoFall» в «NoFallbackControl» не в счёт.</summary>
            public bool Word;
        }

        public void Run(Ctx ctx)
        {
            List<int> games = new List<int>();
            Dictionary<int, string> cmds = new Dictionary<int, string>();
            foreach (ManagementObject p in Util.Wmi("SELECT ProcessId, Name, CommandLine FROM Win32_Process WHERE Name = 'javaw.exe' OR Name = 'java.exe'"))
            {
                int pid;
                if (!int.TryParse(Util.Prop(p, "ProcessId"), out pid)) continue;
                string cmd = Util.Prop(p, "CommandLine");
                string l = cmd.ToLowerInvariant();
                bool game = l.Contains("net.minecraft") || l.Contains("net.fabricmc") || l.Contains("knotclient")
                         || l.Contains("--accesstoken") || l.Contains("--gamedir") || l.Contains("minecraft")
                         || l.Contains("cpw.mods") || l.Contains("net.neoforged") || l.Contains("lastpick");
                if (!game) continue;
                games.Add(pid);
                cmds[pid] = cmd;
            }

            if (games.Count == 0)
            {
                ctx.Add(Sev.Medium, "Minecraft не запущен — память игры не проверена",
                    "Самые хитрые читы не лежат на диске: их вкалывают в уже запущенную игру. Найти их можно только " +
                    "в памяти работающего Minecraft.\r\nДля полной проверки игрок должен запустить игру (как на турнир) " +
                    "и НЕ закрывать её до конца проверки.");
                return;
            }

            foreach (int pid in games) ScanProcess(ctx, pid, cmds[pid]);
        }

        private List<Pat> BuildPatterns()
        {
            List<Pat> pats = new List<Pat>();
            foreach (McSig.Entry e in McSig.Packages)
            {
                pats.Add(new Pat { Text = e.Key, Bytes = Encoding.ASCII.GetBytes(e.Key), Entry = e });
                string dotted = e.Key.Replace('/', '.');
                pats.Add(new Pat { Text = dotted, Bytes = Encoding.ASCII.GetBytes(dotted), Entry = e });
            }
            foreach (McSig.Entry e in McSig.MemoryWords)
                pats.Add(new Pat { Text = e.Key, Bytes = Encoding.ASCII.GetBytes(e.Key), Entry = e, Word = true });
            return pats;
        }

        private void ScanProcess(Ctx ctx, int pid, string cmd)
        {
            IntPtr h = Native.OpenProcess(Native.PROCESS_QUERY_INFORMATION | Native.PROCESS_VM_READ, false, pid);
            if (h == IntPtr.Zero)
            {
                ctx.Add(Sev.Medium, "Нет доступа к памяти игры (PID " + pid + ")",
                    "Windows не дала прочитать память процесса (код " + System.Runtime.InteropServices.Marshal.GetLastWin32Error() + "). " +
                    "Запустите проверку от имени администратора. Если и так не выходит — процесс защищён чем-то сторонним, " +
                    "это само по себе странно для Minecraft.");
                return;
            }

            List<Pat> pats = BuildPatterns();
            Aho ac = new Aho(pats);
            Stopwatch sw = Stopwatch.StartNew();
            long scanned = 0;
            int regionsTotal = 0;
            bool cut = false;

            try
            {
                // 1) Карта памяти
                List<KeyValuePair<long, long>> regions = new List<KeyValuePair<long, long>>();
                long addr = 0;
                Native.MEMORY_BASIC_INFORMATION mbi;
                IntPtr mbiSize = new IntPtr(System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MEMORY_BASIC_INFORMATION)));
                while (Native.VirtualQueryEx(h, new IntPtr(addr), out mbi, mbiSize) != IntPtr.Zero)
                {
                    long baseAddr = mbi.BaseAddress.ToInt64();
                    long size = mbi.RegionSize.ToInt64();
                    if (size <= 0) break;
                    bool readable = mbi.State == Native.MEM_COMMIT
                        && (mbi.Protect & Native.PAGE_GUARD) == 0 && (mbi.Protect & 0xFF) != Native.PAGE_NOACCESS && mbi.Protect != 0
                        && (mbi.Type == Native.MEM_PRIVATE || mbi.Type == Native.MEM_MAPPED);
                    if (readable) regions.Add(new KeyValuePair<long, long>(baseAddr, size));
                    long next = baseAddr + size;
                    if (next <= addr) break;
                    addr = next;
                    if (addr >= 0x7FFFFFFF0000L) break;
                }
                regionsTotal = regions.Count;
                regions.Sort(delegate (KeyValuePair<long, long> a, KeyValuePair<long, long> b) { return a.Value.CompareTo(b.Value); });

                ctx.Say("память Minecraft (PID " + pid + "): " + regions.Count + " областей");

                // 2) Проход
                byte[] buf = new byte[Block];
                foreach (KeyValuePair<long, long> r in regions)
                {
                    long off = 0;
                    int state = 0;   // автомат продолжает между блоками одной области
                    while (off < r.Value)
                    {
                        if (scanned >= BudgetBytes || sw.Elapsed.TotalSeconds > BudgetSeconds) { cut = true; break; }
                        int want = (int)Math.Min(Block, r.Value - off);
                        IntPtr got;
                        if (!Native.ReadProcessMemory(h, new IntPtr(r.Key + off), buf, new IntPtr(want), out got) || got.ToInt64() <= 0)
                            break;
                        int n = (int)got.ToInt64();
                        state = ac.Feed(buf, n, state);
                        scanned += n;
                        off += n;
                    }
                    if (cut) break;
                }
            }
            finally
            {
                Native.CloseHandle(h);
            }
            sw.Stop();

            // 3) Итог — по одной находке на клиент/модуль
            Dictionary<string, List<Pat>> byName = new Dictionary<string, List<Pat>>();
            foreach (Pat p in pats)
            {
                if (p.Count == 0) continue;
                List<Pat> l;
                if (!byName.TryGetValue(p.Entry.Name, out l)) { l = new List<Pat>(); byName[p.Entry.Name] = l; }
                l.Add(p);
            }
            foreach (KeyValuePair<string, List<Pat>> kv in byName)
            {
                Sev lvl = Sev.Info;
                StringBuilder d = new StringBuilder();
                bool isWord = false;
                foreach (Pat p in kv.Value)
                {
                    if (p.Entry.Level > lvl) lvl = p.Entry.Level;
                    isWord |= McSig.MemoryWords.Contains(p.Entry);
                    d.AppendLine("«" + p.Text + "» — " + p.Count + " раз" + (p.Sample != null ? ", рядом: …" + p.Sample + "…" : ""));
                }
                // Одиночное слово в памяти (не пакет) могло прийти из чата — это «опасно», а не «критично»
                if (isWord && lvl == Sev.Critical) lvl = Sev.High;
                ctx.Add(lvl, "В памяти игры: " + kv.Key + " (PID " + pid + ")",
                    d.ToString() +
                    (isWord
                        ? "\r\nНазвание модуля чит-клиента в памяти. Изредка такое слово попадает в память из чата " +
                          "или с табличек — смотрите вместе с остальными находками и спросите игрока."
                        : "\r\nИмя пакета классов этого клиента: JVM загрузила его код в игру. Удаление jar после запуска это не прячет.") +
                    "\r\n\r\nКоманда запуска игры: " + Util.Trunc(cmd, 400));
            }

            ctx.Add(Sev.Info, "Память игры просмотрена (PID " + pid + ")",
                "Прочитано: " + Util.HumanSize(scanned) + " из " + regionsTotal + " областей за " +
                (sw.ElapsedMilliseconds / 1000.0).ToString("0.0") + " с" +
                (cut ? "\r\nОстановлено по лимиту (" + Util.HumanSize(BudgetBytes) + " / " + BudgetSeconds + " с) — самые большие области кучи просмотрены не целиком." : "") +
                "\r\nОбразцов: " + pats.Count + " (пакеты чит-клиентов и названия их модулей).");
        }

        // ══════════════════════════════════════════════════════════
        //  Ахо — Корасик по байтам: один проход на все образцы
        // ══════════════════════════════════════════════════════════

        private class Aho
        {
            private readonly int[] _next;        // [state * 256 + byte] → state
            private readonly List<int>[] _out;   // state → индексы образцов, заканчивающихся здесь
            private readonly List<Pat> _pats;

            public Aho(List<Pat> pats)
            {
                _pats = pats;
                int maxStates = 1;
                foreach (Pat p in pats) maxStates += p.Bytes.Length;
                int[] go = new int[maxStates * 256];
                for (int i = 0; i < go.Length; i++) go[i] = -1;
                List<int>[] outs = new List<int>[maxStates];
                int states = 1;

                for (int pi = 0; pi < pats.Count; pi++)
                {
                    int s = 0;
                    foreach (byte b in pats[pi].Bytes)
                    {
                        int k = s * 256 + b;
                        if (go[k] < 0) go[k] = states++;
                        s = go[k];
                    }
                    if (outs[s] == null) outs[s] = new List<int>();
                    outs[s].Add(pi);
                }

                int[] fail = new int[states];
                Queue<int> q = new Queue<int>();
                for (int b = 0; b < 256; b++)
                {
                    int t = go[b];
                    if (t < 0) go[b] = 0;
                    else { fail[t] = 0; q.Enqueue(t); }
                }
                while (q.Count > 0)
                {
                    int s = q.Dequeue();
                    if (outs[fail[s]] != null)
                    {
                        if (outs[s] == null) outs[s] = new List<int>();
                        outs[s].AddRange(outs[fail[s]]);
                    }
                    for (int b = 0; b < 256; b++)
                    {
                        int k = s * 256 + b;
                        int t = go[k];
                        if (t < 0) go[k] = go[fail[s] * 256 + b];
                        else
                        {
                            fail[t] = go[fail[s] * 256 + b];
                            q.Enqueue(t);
                        }
                    }
                }

                _next = new int[states * 256];
                Array.Copy(go, _next, states * 256);
                _out = new List<int>[states];
                Array.Copy(outs, _out, states);
            }

            public int Feed(byte[] buf, int n, int state)
            {
                int[] next = _next;
                for (int i = 0; i < n; i++)
                {
                    state = next[(state << 8) | buf[i]];
                    if (_out[state] == null) continue;
                    foreach (int pi in _out[state])
                    {
                        Pat p = _pats[pi];
                        if (p.Word)
                        {
                            int st = i + 1 - p.Bytes.Length;
                            // слева не буква (KillAura, а не xKillAura), справа не строчная буква/цифра
                            // (KillAura; KillAura$1 KillAuraModule — да, NoFallback — нет)
                            if (st > 0 && IsLetter(buf[st - 1])) continue;
                            if (i + 1 < n && (IsLower(buf[i + 1]) || IsDigit(buf[i + 1]))) continue;
                        }
                        p.Count++;
                        if (p.Sample == null) p.Sample = Around(buf, n, i + 1 - p.Bytes.Length, p.Bytes.Length);
                    }
                }
                return state;
            }

            private static bool IsLower(byte c) { return c >= (byte)'a' && c <= (byte)'z'; }
            private static bool IsDigit(byte c) { return c >= (byte)'0' && c <= (byte)'9'; }
            private static bool IsLetter(byte c) { return IsLower(c) || (c >= (byte)'A' && c <= (byte)'Z'); }

            /// <summary>Печатные символы вокруг совпадения — чтобы модератор видел, откуда строка.</summary>
            private static string Around(byte[] buf, int n, int start, int len)
            {
                int a = Math.Max(0, start - 40), b = Math.Min(n, start + len + 40);
                StringBuilder sb = new StringBuilder(b - a);
                for (int i = a; i < b; i++)
                {
                    byte c = buf[i];
                    sb.Append(c >= 32 && c < 127 ? (char)c : '·');
                }
                return sb.ToString();
            }
        }
    }
}
