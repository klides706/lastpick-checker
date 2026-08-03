using System;
using System.Collections.Generic;

namespace LastPickChecker
{
    public class Hit
    {
        public Sev Level;
        public string Word;
        public string Why;
    }

    /// <summary>
    /// База ключевых слов. Сравнение всегда по строке в нижнем регистре.
    /// Word = true означает «только как отдельное слово»: так «xray» не срабатывает на «antixray».
    /// </summary>
    public static class Sig
    {
        private class P
        {
            public string W;
            public Sev L;
            public string Why;
            public bool Word;
        }

        private static readonly List<P> Patterns = new List<P>();

        static Sig()
        {
            // --- Названия чит-клиентов: достаточно уникальны, ищем подстрокой ---
            Add(Sev.Critical, "название чит-клиента", false,
                "vape", "wurst", "liquidbounce", "meteorclient", "meteor-client", "futureclient",
                "sigmaclient", "novoline", "riseclient", "rise client", "entropyclient", "aristois",
                "inertiaclient", "fluxclient", "flux b", "huzuni", "jigsawclient", "salhack",
                "wolframclient", "kiloclient", "doomsdayclient", "seppuku", "forgehax", "rusherhack",
                "phobosclient", "celestialclient", "tenacityclient", "astolfoclient", "exhibitionclient",
                "moonclient", "moon client", "medusaclient", "atomicclient", "dripclient", "slinkyhack",
                "nightmareclient", "ghostclient", "ghost client", "impactclient", "impact-client",
                "trollhack", "skidclient", "cheatengine", "cheat engine",
                // СНГ-сцена
                "nursultan", "deadcode", "akrien", "vexide", "zamorozka", "expensive client",
                "excellent client", "astral client", "prestige client", "sapphire client",
                // свежее и «призрачное»
                "voil client", "volt client", "fdp client", "cold bypassing", "bypassing.gg",
                "kamiblue", "kami blue", "gamesense", "pyro client", "ares client", "osiris client",
                "cookie client", "trouser streak", "xenon client", "jello client", "bleach client",
                "rice client", "mercury client", "zeus client", "skillclient", "ambient client",
                "nether client", "raven b", "jloader", "nekoclient",
                // загрузчики-инжекторы для jar игры
                "weaveloader", "weave loader", "weave-loader",
                // ещё клиенты, попадавшиеся на проверках
                "matix", "wexside", "jhack", "reap client", "sunrise b", "eclipse b",
                "vsc client", "kirka", "wexos", "rockstar client", "spectre client",
                "atlas client", "genesis client", "quantum client", "helix client");

            // Старая школа 1.8 PvP
            Add(Sev.Critical, "название чит-клиента", false,
                "weepcraft", "hexoxide", "resilience client", "kryptonite", "winterware", "yaeger",
                "reflex client", "metro client", "sto client", "xylo client", "rekt client",
                "alien client", "ratz client", "bacon client", "sky client", "zephyr client",
                "wurst7", "liquidlauncher", "vape loader", "vapelite", "vape lite");

            // Свежая волна 1.20–1.21
            Add(Sev.Critical, "название чит-клиента", false,
                "matix", "matix client", "wexside", "cheeto client", "aurora client", "vector client", "onyx client",
                "reaper client", "solstice client", "eclipse client", "nebula client",
                "fusion client", "crystal client", "augustus client", "hypnotic client",
                "sculk client", "obsidian client", "sunrise client", "twilight client",
                "raven client", "ravenb", "raven b+", "wolfram client", "kilo client");

            // Bedrock и мобильные
            Add(Sev.Critical, "чит для Bedrock", false,
                "horion", "toolbox for minecraft", "packet toolbox", "flarial", "onix client", "prax client",
                "ambrosial", "nitr0 client", "packet client", "zephyr bedrock", "materialbin");

            // Короткие/неоднозначные имена — только как отдельное слово
            Add(Sev.Critical, "название чит-клиента", true,
                "konas", "augustus", "nodus", "zeroday", "sigma5", "celka", "fatality", "weave",
                "koks", "jello", "huzuni", "wurst", "novoline", "astolfo", "phobos", "medusa",
                "tenacity", "exhibition", "doomsday", "slinky", "entropy", "inertia",
                "нурсултан", "вейп", "сигма", "челка", "заморозка", "читклиент", "чит-клиент");

            // Названия читерских функций, которые светятся в конфигах и логах
            Add(Sev.Critical, "читерская функция", true,
                "chestesp", "chest esp", "nuker", "fastbreak", "fast break", "fastplace",
                "autoanvil", "autoarmor", "speedmine", "criticals", "tracers", "aimassist",
                "reachbypass", "hitboxes", "antibot", "blocksmc bypass", "grim bypass",
                "vulcan bypass", "intave bypass", "matrix bypass", "polar bypass",
                "ncp bypass", "aac bypass", "verus bypass");

            // --- Читерские функции ---
            Add(Sev.Critical, "читерская функция", true,
                "killaura", "kill aura", "aimbot", "aim assist", "aimassist",
                "autoclicker", "auto clicker", "autoclick", "triggerbot",
                "xray", "x-ray", "wallhack", "wall hack", "esphack", "esp hack",
                "reach hack", "reachhack", "hitbox", "freecam", "nofall", "no fall",
                "velocityhack", "antikb", "autototem", "autocrystal", "scaffold",
                "injector", "dllinject", "dll inject", "jarinject", "jar injector",
                "bypass anticheat", "anticheat bypass");

            Add(Sev.High, "мод автоматизации, запрещённый на турнирах", true,
                "baritone", "fullbright", "bhop");

            // --- Софт зачистки следов ---
            Add(Sev.High, "софт зачистки следов", false,
                "bleachbit", "ccleaner", "privazer", "wise disk cleaner", "secure eraser",
                "kcleaner", "bcwipe", "sdelete", "usboblivion", "privacy eraser",
                "history cleaner", "timestomp", "setmace", "shellbagsview", "regshot");

            Add(Sev.Medium, "программа массовой чистки системы", false,
                "glary utilities", "advanced systemcare", "revo uninstaller", "wise registry");

            // --- Работа с памятью и байткодом ---
            Add(Sev.Medium, "инструмент работы с памятью процессов", false,
                "processhacker", "process hacker", "system informer", "x64dbg", "x32dbg",
                "ollydbg", "ida64", "windbg", "extreme injector", "xenos", "hxd", "reclass",
                "sandboxie");

            Add(Sev.Medium, "декомпилятор Java — им правят jar игры", false,
                "recaf", "bytecodeviewer", "jd-gui", "fernflower", "jadx", "javadecompiler");

            Add(Sev.Low, "виртуальная машина / песочница", false,
                "vmware", "virtualbox", "qemu", "parallels desktop");

            // --- Железо для аппаратных макросов ---
            Add(Sev.Medium, "плата, программируемая как мышь/клавиатура", false,
                "arduino", "pro micro", "teensy", "kmbox", "km-box", "raspberry pi pico",
                "rp2040", "digispark", "attiny85", "bluepill", "titan one", "cronus", "xim apex");

            Add(Sev.Medium, "устройство подмены ввода / захвата картинки", true,
                "leonardo", "kvm", "capture card");

            // --- Общие слова: сами по себе не улика ---
            Add(Sev.Low, "подозрительное слово", true,
                "cheat", "hack", "чит", "хак", "macro", "макрос", "ahk", "aim", "esp",
                "ghost", "loader", "crack", "silent", "clicker");

            Add(Sev.Low, "подозрительное слово", false,
                "mouserecorder", "autohotkey", "jnativehook", "keyauth", "spoofer",
                "hwid spoof", "undetected", "autofish");

            // --- Готовые автокликеры и макро-программы ---
            Add(Sev.Critical, "программа-автокликер", false,
                "op auto clicker", "opautoclicker", "gs auto clicker", "speed auto clicker",
                "free auto clicker", "murgaa", "fast clicker", "mouse clicker", "autoclicker");

            Add(Sev.High, "программа записи макросов", false,
                "tinytask", "jitbit macro", "pulover", "macro recorder", "macrorecorder",
                "x-mouse button control", "xmousebuttoncontrol", "rewasd", "keyran");
        }

        private static void Add(Sev level, string why, bool word, params string[] words)
        {
            foreach (string w in words)
                Patterns.Add(new P { W = w, L = level, Why = why, Word = word });
        }

        /// <summary>Расширения, интересные среди удалённых файлов.</summary>
        public static readonly string[] HotExt = {
            ".jar", ".exe", ".dll", ".zip", ".rar", ".7z", ".bat", ".cmd", ".ps1", ".vbs",
            ".msi", ".scr", ".sys", ".ahk"
        };

        /// <summary>Сторонние лаунчеры и клиенты Minecraft — просто перечислить в отчёте.</summary>
        public static readonly string[] Launchers = {
            "tlauncher", "lunar client", "lunarclient", "badlion", "feather", "labymod",
            "prismlauncher", "multimc", "polymc", "atlauncher", "gdlauncher", "curseforge",
            "salwyrr", "legacy launcher", "cristalix", "mcskill"
        };

        /// <summary>
        /// Заведомо безобидные имена, внутри которых лежат наши ключевые слова.
        /// Перед поиском они затираются пробелами, иначе Fabric'овский dev-launch-injector
        /// и любой antixray-плагин попадают в критичные находки.
        /// </summary>
        private static readonly string[] Benign = {
            "resiliencehub", "resilience hub", "xray vpn", "xray-core",
            "authlib-injector",                       // наш лаунчер, штатная библиотека авторизации
            "dev-launch-injector", "launch-injector", "antixray", "anti-xray", "anti_xray",
            "anticheat", "anti-cheat", "nocheatplus", "cheatprevention", "anti-hack",
            "antihack", "hackathon", "no-cheat",
            // популярные АНТИчиты — их jar'ы и логи не должны попадать в находки
            "grimac", "grim anticheat", "vulcan", "intave", "matrix anticheat", "spartan",
            "verus", "themis", "polar anticheat", "negativity", "aac"
        };

        /// <summary>Границы безобидных имён в строке: [начало, конец).</summary>
        private static List<int[]> BenignRanges(string t)
        {
            List<int[]> res = new List<int[]>();
            foreach (string b in Benign)
            {
                int from = 0;
                while (true)
                {
                    int i = t.IndexOf(b, from, StringComparison.Ordinal);
                    if (i < 0) break;
                    res.Add(new int[] { i, i + b.Length });
                    from = i + b.Length;
                }
            }
            return res;
        }

        /// <summary>
        /// Совпадение гасится, только если ЦЕЛИКОМ лежит внутри безобидного имени.
        /// Так «cheat» внутри «anticheat» отбрасывается, а «vulcan bypass» — нет,
        /// хотя «vulcan» и стоит в списке античитов.
        /// </summary>
        private static bool Covered(List<int[]> ranges, int start, int end)
        {
            foreach (int[] r in ranges)
                if (r[0] <= start && end <= r[1]) return true;
            return false;
        }

        private static bool IsWordChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_';
        }

        private static bool Has(string hay, string needle, bool wholeWord, List<int[]> benign)
        {
            int from = 0;
            while (from <= hay.Length - needle.Length)
            {
                int i = hay.IndexOf(needle, from, StringComparison.Ordinal);
                if (i < 0) return false;
                int end = i + needle.Length;

                if (!Covered(benign, i, end))
                {
                    if (!wholeWord) return true;

                    char before = i > 0 ? hay[i - 1] : ' ';
                    char after = end < hay.Length ? hay[end] : ' ';
                    if (!IsWordChar(before) && !IsWordChar(after)) return true;
                }

                from = i + 1;
            }
            return false;
        }

        /// <summary>Проверяет строку (имя файла, путь, заголовок окна) по всей базе.</summary>
        public static List<Hit> Scan(string text)
        {
            List<Hit> hits = new List<Hit>();
            if (string.IsNullOrEmpty(text)) return hits;
            string t = text.ToLowerInvariant();
            List<int[]> benign = BenignRanges(t);

            bool serious = false;
            foreach (P p in Patterns)
            {
                if (p.L <= Sev.Low) continue;
                if (!Has(t, p.W, p.Word, benign)) continue;
                hits.Add(new Hit { Level = p.L, Word = p.W, Why = p.Why });
                serious = true;
            }

            // Общие слова добавляем только если ничего серьёзнее не нашлось — иначе засоряют
            if (!serious)
            {
                foreach (P p in Patterns)
                {
                    if (p.L > Sev.Low) continue;
                    if (!Has(t, p.W, p.Word, benign)) continue;
                    hits.Add(new Hit { Level = p.L, Word = p.W, Why = p.Why });
                    break;
                }
            }

            return hits;
        }

        /// <summary>Худший уровень из найденного (Info, если чисто).</summary>
        public static Sev Level(string text)
        {
            Sev s = Sev.Info;
            foreach (Hit h in Scan(text))
                if (h.Level > s) s = h.Level;
            return s;
        }

        public static Sev Worst(List<Hit> hits)
        {
            Sev s = Sev.Info;
            foreach (Hit h in hits)
                if (h.Level > s) s = h.Level;
            return s;
        }

        public static string Words(List<Hit> hits)
        {
            List<string> parts = new List<string>();
            foreach (Hit h in hits)
            {
                string p = h.Word + " (" + h.Why + ")";
                if (!parts.Contains(p)) parts.Add(p);
            }
            return string.Join(", ", parts.ToArray());
        }

        public static bool IsHotExtension(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.ToLowerInvariant();
            foreach (string e in HotExt)
                if (n.EndsWith(e, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>Пути, где нормальному софту делать нечего.</summary>
        public static bool IsShadyLocation(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string p = path.ToLowerInvariant();
            return p.Contains("\\temp\\") || p.Contains("\\downloads\\") || p.Contains("\\загрузки\\")
                || p.Contains("\\appdata\\local\\temp") || p.Contains("\\public\\") || p.Contains("\\recycle");
        }
    }
}
