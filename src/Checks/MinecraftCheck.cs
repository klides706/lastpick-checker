using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace LastPickChecker
{
    /// <summary>
    /// Разбор папок Minecraft: моды (с манифестами и пакетами классов), версии, логи, конфиги чит-клиентов,
    /// аргументы запуска, сторонние лаунчеры.
    ///
    /// 02.12.2026: раньше чекер смотрел только .lastpick-mc\mods — а наш лаунчер кладёт игру в
    /// .lastpick-mc\game, то есть моды игроков LastPick не проверялись вообще. Плюс jar теперь разбирается
    /// по содержимому: переименованный в «sodium.jar» Meteor ловится по id в fabric.mod.json и по пакету
    /// meteordevelopment/meteorclient внутри.
    /// </summary>
    public class MinecraftCheck : ICheck
    {
        public string Name { get { return "Minecraft — моды, версии, логи"; } }
        public string Category { get { return "Minecraft"; } }
        public bool NeedsAdmin { get { return false; } }
        public bool NeedsUiThread { get { return false; } }

        /// <summary>
        /// Маркеры в логах игры. 02.12.2026: убраны «future», «sigma», «impact», «rise», «cheat», «hack» —
        /// на живом логе они срабатывали на CompletableFuture, ники в чате («LizokSigma1») и сообщения
        /// сервера. Строки чата ([CHAT]) не смотрим вовсе, совпадение — только целым словом.
        /// </summary>
        private static readonly string[] LogMarkers = {
            "javaagent", "-agentlib", "-agentpath", "premain", "attach api",
            "killaura", "aimbot", "autoclicker", "triggerbot", "xray", "x-ray", "wurst", "meteor-client", "meteorclient",
            "liquidbounce", "vape", "novoline", "baritone", "aristois", "rusherhack", "thunderhack", "nursultan"
        };

        private int _jarsSeen;

        public void Run(Ctx ctx)
        {
            List<string> dirs = FindGameDirs();

            if (dirs.Count == 0)
            {
                ctx.Add(Sev.Medium, "Папка Minecraft не найдена",
                    "Ни .minecraft, ни .lastpick-mc, ни папок популярных лаунчеров не обнаружено. " +
                    "Игрок мог перенести игру — уточните, откуда он запускает Minecraft.");
                return;
            }

            ctx.Add(Sev.Info, "Найдено папок игры: " + dirs.Count, string.Join("\r\n", dirs.ToArray()));

            foreach (string dir in dirs)
            {
                ctx.Say("Minecraft: " + dir);
                ctx.Add(Sev.Info, "Папка игры: " + dir,
                    "Создана: " + Util.Time(Directory.GetCreationTime(dir)) +
                    "\r\nИзменена: " + Util.Time(Directory.GetLastWriteTime(dir)));

                Mods(ctx, dir);
                CheatFolders(ctx, dir);
                Versions(ctx, dir);
                Logs(ctx, dir);
                Profiles(ctx, dir);
                DeletedInside(ctx, dir);
            }

            OtherLaunchers(ctx);
            ctx.Add(Sev.Info, "Модов и jar разобрано: " + _jarsSeen, "По манифесту, пакетам классов и именам файлов внутри.");
        }

        // ══════════════════════════════════════════════════════════
        //  Где лежит игра
        // ══════════════════════════════════════════════════════════

        private static bool IsGameName(string n)
        {
            return n == ".minecraft" || n == "minecraft" || n == ".lastpick-mc" || n.StartsWith(".lastpick", StringComparison.Ordinal);
        }

        private static void AddDir(List<string> res, string d)
        {
            if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) return;
            foreach (string r in res) if (string.Equals(r, d, StringComparison.OrdinalIgnoreCase)) return;
            res.Add(d);
        }

        /// <summary>Папки «экземпляров» лаунчеров: в каждой своя игра со своими модами.</summary>
        private static void AddInstances(List<string> res, string instancesRoot)
        {
            if (!Directory.Exists(instancesRoot)) return;
            string[] subs;
            try { subs = Directory.GetDirectories(instancesRoot); }
            catch { return; }
            foreach (string inst in subs)
            {
                // Prism/MultiMC: <inst>\.minecraft или <inst>\minecraft; CurseForge/ATLauncher/Modrinth: сам <inst>
                string a = Path.Combine(inst, ".minecraft"), b = Path.Combine(inst, "minecraft");
                if (Directory.Exists(a)) AddDir(res, a);
                else if (Directory.Exists(b)) AddDir(res, b);
                else if (Directory.Exists(Path.Combine(inst, "mods")) || Directory.Exists(Path.Combine(inst, "logs")))
                    AddDir(res, inst);
            }
        }

        private List<string> FindGameDirs()
        {
            List<string> res = new List<string>();
            string appdata = Util.Env("APPDATA"), local = Util.Env("LOCALAPPDATA"), home = Util.Env("USERPROFILE");

            List<string> roots = new List<string>();
            roots.Add(appdata);
            roots.Add(local);
            roots.Add(home);
            roots.Add(Path.Combine(home, "Desktop"));
            roots.Add(Path.Combine(home, "Documents"));
            roots.Add(Path.Combine(home, "Downloads"));
            roots.Add(Path.Combine(home, "OneDrive\\Desktop"));
            roots.Add(Path.Combine(home, "OneDrive\\Рабочий стол"));

            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                string[] subs;
                try { subs = Directory.GetDirectories(root); }
                catch { continue; }

                foreach (string s in subs)
                {
                    string n = Path.GetFileName(s).ToLowerInvariant();
                    if (!IsGameName(n)) continue;
                    AddDir(res, s);
                    // Лаунчер LastPick: сама игра (mods, logs, versions) лежит в подпапке game
                    if (n.StartsWith(".lastpick", StringComparison.Ordinal)) AddDir(res, Path.Combine(s, "game"));
                }
            }

            // Игроки ходят с разными лаунчерами, и папку игры там можно перенести куда угодно.
            // Поэтому, кроме стандартных мест, берём её у самих лаунчеров и у запущенной игры.
            foreach (string d in DirsFromRunningGame()) AddDir(res, d);
            foreach (string d in DirsFromLauncherConfigs(appdata)) AddDir(res, d);

            // Популярные лаунчеры с экземплярами
            if (!string.IsNullOrEmpty(appdata))
            {
                AddInstances(res, Path.Combine(appdata, "PrismLauncher\\instances"));
                AddInstances(res, Path.Combine(appdata, "PolyMC\\instances"));
                AddInstances(res, Path.Combine(appdata, ".minecraft\\instances"));
                AddInstances(res, Path.Combine(appdata, "ModrinthApp\\profiles"));
                AddInstances(res, Path.Combine(appdata, "com.modrinth.theseus\\profiles"));
                AddInstances(res, Path.Combine(appdata, "ATLauncher\\instances"));
                AddInstances(res, Path.Combine(appdata, "gdlauncher_next\\instances"));
                AddInstances(res, Path.Combine(appdata, "gdlauncher_carbon\\data\\instances"));
                AddDir(res, Path.Combine(appdata, ".feather"));
                AddDir(res, Path.Combine(appdata, ".tlauncher\\legacy\\Minecraft\\game"));
            }
            if (!string.IsNullOrEmpty(home))
            {
                AddInstances(res, Path.Combine(home, "curseforge\\minecraft\\Instances"));
                AddInstances(res, Path.Combine(home, "Documents\\Curse\\Minecraft\\Instances"));
                AddDir(res, Path.Combine(home, ".lunarclient\\offline\\multiver"));
                AddInstances(res, Path.Combine(home, "MultiMC\\instances"));
            }

            // Диски: C:\Games\... и подобное, только два уровня
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    string[] top;
                    try { top = Directory.GetDirectories(d.RootDirectory.FullName); }
                    catch { continue; }
                    foreach (string t in top)
                    {
                        string n = Path.GetFileName(t).ToLowerInvariant();
                        if (IsGameName(n)) { AddDir(res, t); continue; }
                        if (n == "multimc" || n == "prismlauncher") { AddInstances(res, Path.Combine(t, "instances")); continue; }
                        if (n != "games" && n != "игры" && n != "minecraft servers") continue;
                        try
                        {
                            foreach (string t2 in Directory.GetDirectories(t))
                            {
                                string n2 = Path.GetFileName(t2).ToLowerInvariant();
                                if (IsGameName(n2)) AddDir(res, t2);
                                if (n2 == "multimc" || n2 == "prismlauncher") AddInstances(res, Path.Combine(t2, "instances"));
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }

            return res;
        }

        private static readonly Regex ReGameDirArg = new Regex("--gameDir\\s+(?:\"([^\"]+)\"|(\\S+))", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ReProfileGameDir = new Regex("\"gameDir\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)+)\"", RegexOptions.Compiled);

        /// <summary>Папка игры у запущенного Minecraft: любой лаунчер передаёт её аргументом --gameDir.</summary>
        private static List<string> DirsFromRunningGame()
        {
            List<string> res = new List<string>();
            try
            {
                foreach (System.Management.ManagementObject p in Util.Wmi("SELECT CommandLine FROM Win32_Process WHERE Name = 'javaw.exe' OR Name = 'java.exe'"))
                {
                    Match m = ReGameDirArg.Match(Util.Prop(p, "CommandLine"));
                    if (!m.Success) continue;
                    string d = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                    if (Directory.Exists(d)) res.Add(d);
                }
            }
            catch { }
            return res;
        }

        /// <summary>
        /// Свои папки игры из настроек лаунчеров: профили официального лаунчера и TLauncher
        /// (launcher_profiles.json → gameDir), настройки TLauncher (minecraft.gamedir),
        /// перенесённая папка экземпляров Prism/PolyMC/MultiMC (InstanceDir).
        /// </summary>
        private static List<string> DirsFromLauncherConfigs(string appdata)
        {
            List<string> res = new List<string>();
            if (string.IsNullOrEmpty(appdata)) return res;
            try
            {
                foreach (string pf in new string[] {
                    Path.Combine(appdata, ".minecraft\\launcher_profiles.json"),
                    Path.Combine(appdata, ".minecraft\\launcher_profiles_microsoft_store.json"),
                    Path.Combine(appdata, ".minecraft\\TlauncherProfiles.json") })
                {
                    if (!File.Exists(pf)) continue;
                    string t = File.ReadAllText(pf);
                    foreach (Match m in ReProfileGameDir.Matches(t))
                    {
                        string d = Regex.Unescape(m.Groups[1].Value);
                        if (Directory.Exists(d)) res.Add(d);
                    }
                }

                string tl = Path.Combine(appdata, ".tlauncher");
                if (Directory.Exists(tl))
                    foreach (string f in Util.SafeFiles(tl, "*.properties", SearchOption.TopDirectoryOnly))
                        foreach (string line in File.ReadAllLines(f))
                        {
                            int eq = line.IndexOf('=');
                            if (eq <= 0 || line.Substring(0, eq).Trim().ToLowerInvariant() != "minecraft.gamedir") continue;
                            string d = line.Substring(eq + 1).Trim().Replace("\\:", ":").Replace("\\\\", "\\");
                            if (Directory.Exists(d)) res.Add(d);
                        }

                foreach (string[] cfg in new string[][] {
                    new string[] { Path.Combine(appdata, "PrismLauncher"), "prismlauncher.cfg" },
                    new string[] { Path.Combine(appdata, "PolyMC"), "polymc.cfg" } })
                {
                    string f = Path.Combine(cfg[0], cfg[1]);
                    if (!File.Exists(f)) continue;
                    foreach (string line in File.ReadAllLines(f))
                    {
                        if (!line.StartsWith("InstanceDir=", StringComparison.OrdinalIgnoreCase)) continue;
                        string d = line.Substring("InstanceDir=".Length).Trim();
                        if (!Path.IsPathRooted(d)) d = Path.Combine(cfg[0], d);
                        AddInstances(res, d);
                    }
                }
            }
            catch { }
            return res;
        }

        // ══════════════════════════════════════════════════════════
        //  Моды
        // ══════════════════════════════════════════════════════════

        private void Mods(Ctx ctx, string dir)
        {
            List<string> modDirs = new List<string>();
            try
            {
                foreach (string d in Directory.GetDirectories(dir))
                {
                    string n = Path.GetFileName(d).ToLowerInvariant();
                    if (n == "mods" || n.StartsWith("mods-", StringComparison.Ordinal) || n == "user-mods" ||
                        n == "resourcepacks" || n == "shaderpacks" || n == "config")
                        modDirs.Add(d);
                }
            }
            catch { }

            foreach (string md in modDirs)
            {
                bool isConfig = Path.GetFileName(md).Equals("config", StringComparison.OrdinalIgnoreCase);
                if (isConfig) ConfigNames(ctx, md);

                List<string> jars = new List<string>();
                foreach (string f in Util.SafeFiles(md, "*.jar", SearchOption.AllDirectories)) jars.Add(f);
                foreach (string f in Util.SafeFiles(md, "*.jar.disabled", SearchOption.AllDirectories)) jars.Add(f);
                foreach (string f in Util.SafeFiles(md, "*.zip", SearchOption.AllDirectories)) jars.Add(f);
                if (jars.Count == 0) continue;

                StringBuilder list = new StringBuilder();
                foreach (string j in jars)
                {
                    _jarsSeen++;
                    string rel = j.Substring(md.Length).TrimStart('\\');
                    string sha = Util.Sha1(j);
                    JarInfo info = InspectJar(j);
                    list.AppendLine(rel + (info.Id.Length > 0 ? "   [" + info.Id + "]" : "") + "   " +
                        Util.HumanSize(Util.SizeOf(j)) + "   изменён " + Util.Time(Util.Modified(j)) + "   sha1=" + sha);

                    Sev lvl = Sev.Info;
                    List<string> why = new List<string>();

                    // 1) id мода из манифеста — его переименованием файла не спрятать
                    McSig.Entry byId = McSig.FindModId(info.Id);
                    if (byId != null) { lvl = Max(lvl, byId.Level); why.Add("id мода «" + info.Id + "» — это " + byId.Name); }
                    McSig.Entry byPart = McSig.FindModIdPart(info.Id + " " + info.Name);
                    if (byPart != null && byId == null) { lvl = Max(lvl, byPart.Level); why.Add("в id/названии мода: " + byPart.Name); }

                    // 2) аддон Meteor: точка входа «meteor» или зависимость от meteor-client
                    if (info.MeteorAddon) { lvl = Max(lvl, Sev.Critical); why.Add("аддон Meteor Client (точка входа «meteor» / зависимость meteor-client)"); }

                    // 3) пакеты чит-клиентов внутри jar
                    foreach (McSig.Entry p in info.Packages) { lvl = Max(lvl, p.Level); why.Add("внутри пакет " + p.Key + " — " + p.Name); }

                    // 4) ключевые слова в имени файла и в ПРОСТЫХ именах классов (KillAura.class, AutoClicker.class).
                    //    Пути пакетов не смотрим: у честных модов бывают папки совместимости вроде
                    //    voicechat/integration/freecam — это не чит, а поддержка чужого мода.
                    List<Hit> hits = Sig.Scan(rel);
                    foreach (string ent in info.Entries)
                    {
                        if (!ent.EndsWith(".class", StringComparison.OrdinalIgnoreCase)) continue;
                        string simple = ent.Substring(ent.LastIndexOf('/') + 1);
                        simple = simple.Substring(0, simple.Length - 6);
                        int dollar = simple.IndexOf('$');
                        if (dollar > 0) simple = simple.Substring(0, dollar);
                        if (simple.EndsWith("Mixin", StringComparison.Ordinal) || simple.EndsWith("Compat", StringComparison.Ordinal)) continue;
                        hits.AddRange(Sig.Scan(simple));
                    }
                    if (hits.Count > 0)
                    {
                        Sev hl = Sig.Worst(hits);
                        // имена классов в чужом моде — улика слабее манифеста; «мелочь» не поднимаем
                        if (hl > Sev.Low) { lvl = Max(lvl, hl); why.Add("совпадения: " + Sig.Words(hits)); }
                    }

                    // 5) переименованный мод: имя файла не похоже на id
                    if ((byId != null || info.MeteorAddon || info.Packages.Count > 0) && info.Id.Length > 0 &&
                        Path.GetFileName(j).ToLowerInvariant().IndexOf(info.Id.ToLowerInvariant(), StringComparison.Ordinal) < 0)
                        why.Add("файл назван «" + Path.GetFileName(j) + "», а внутри «" + info.Id + "» — мод ПЕРЕИМЕНОВАН");

                    if (lvl <= Sev.Info) continue;

                    ctx.Add(lvl, "Мод в " + Path.GetFileName(md) + ": " + Path.GetFileName(j) +
                            (info.Name.Length > 0 ? " (" + info.Name + ")" : ""),
                        "Путь: " + j +
                        "\r\nМод: " + (info.Id.Length > 0 ? info.Id : "—") + (info.Name.Length > 0 ? " / " + info.Name : "") +
                        (info.Loader.Length > 0 ? "   [" + info.Loader + "]" : "") +
                        "\r\nРазмер: " + Util.HumanSize(Util.SizeOf(j)) +
                        "\r\nИзменён: " + Util.Time(Util.Modified(j)) +
                        "\r\nSHA-1: " + sha +
                        "\r\n\r\nПочему: " + string.Join("\r\n       ", why.ToArray()), Util.Modified(j));
                }

                ctx.Add(Sev.Info, "Содержимое " + Path.GetFileName(md) + " (" + jars.Count + ")",
                    Util.Trunc(list.ToString(), 12000));
            }
        }

        private static Sev Max(Sev a, Sev b) { return a > b ? a : b; }

        /// <summary>Имена файлов в config: чит-клиенты и иксрей оставляют там свои настройки.</summary>
        private void ConfigNames(Ctx ctx, string cfgDir)
        {
            int n = 0;
            foreach (string f in Util.SafeFiles(cfgDir, "*", SearchOption.AllDirectories))
            {
                if (++n > 3000) break;
                string name = Path.GetFileName(f);
                McSig.Entry e = McSig.FindModIdPart(Path.GetFileNameWithoutExtension(name));
                List<Hit> hits = Sig.Scan(name);
                Sev lvl = Sig.Worst(hits);
                if (e != null && e.Level > lvl) lvl = e.Level;
                if (lvl < Sev.Medium) continue;
                ctx.Add(lvl, "Настройки мода в config: " + name,
                    "Путь: " + f +
                    "\r\nИзменён: " + Util.Time(Util.Modified(f)) +
                    (e != null ? "\r\nПохоже на: " + e.Name : "") +
                    (hits.Count > 0 ? "\r\nСовпадения: " + Sig.Words(hits) : "") +
                    "\r\nФайл настроек остаётся и после удаления самого мода.", Util.Modified(f));
            }
        }

        public class JarInfo
        {
            public string Id = "", Name = "", Loader = "";
            public bool MeteorAddon;
            public List<McSig.Entry> Packages = new List<McSig.Entry>();
            public List<string> Entries = new List<string>();
        }

        private static readonly Regex ReFabricId = new Regex("\"id\"\\s*:\\s*\"([^\"]{1,80})\"", RegexOptions.Compiled);
        private static readonly Regex ReFabricName = new Regex("\"name\"\\s*:\\s*\"([^\"]{1,120})\"", RegexOptions.Compiled);
        private static readonly Regex ReTomlId = new Regex("modId\\s*=\\s*\"([^\"]{1,80})\"", RegexOptions.Compiled);
        private static readonly Regex ReTomlName = new Regex("displayName\\s*=\\s*\"([^\"]{1,120})\"", RegexOptions.Compiled);
        private static readonly Regex ReInfoId = new Regex("\"modid\"\\s*:\\s*\"([^\"]{1,80})\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ReMeteorEntry = new Regex("\"meteor\"\\s*:\\s*\\[", RegexOptions.Compiled);
        private static readonly Regex ReMeteorDep = new Regex("\"meteor-client\"\\s*:", RegexOptions.Compiled);

        /// <summary>Манифест, пакеты и имена файлов внутри jar. Jar больше 150 МБ не открываем.</summary>
        public static JarInfo InspectJar(string jar)
        {
            JarInfo info = new JarInfo();
            try
            {
                if (Util.SizeOf(jar) > 150L * 1024 * 1024) return info;
                using (FileStream fs = new FileStream(jar, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (ZipArchive z = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    HashSet<string> pk = new HashSet<string>();
                    int n = 0;
                    foreach (ZipArchiveEntry e in z.Entries)
                    {
                        string full = e.FullName;
                        if (++n <= 6000) info.Entries.Add(full);
                        foreach (McSig.Entry p in McSig.Packages)
                            if (full.StartsWith(p.Key, StringComparison.Ordinal) && pk.Add(p.Key)) info.Packages.Add(p);

                        string low = full.ToLowerInvariant();
                        if (low == "fabric.mod.json" || low == "quilt.mod.json")
                        {
                            string t = ReadEntry(e, 256 * 1024);
                            info.Loader = low == "fabric.mod.json" ? "Fabric" : "Quilt";
                            Match m = ReFabricId.Match(t);
                            if (m.Success && info.Id.Length == 0) info.Id = m.Groups[1].Value;
                            m = ReFabricName.Match(t);
                            if (m.Success && info.Name.Length == 0) info.Name = m.Groups[1].Value;
                            if (ReMeteorEntry.IsMatch(t) || ReMeteorDep.IsMatch(t)) info.MeteorAddon = true;
                        }
                        else if (low == "meta-inf/mods.toml" || low == "meta-inf/neoforge.mods.toml")
                        {
                            string t = ReadEntry(e, 256 * 1024);
                            info.Loader = low.Contains("neoforge") ? "NeoForge" : "Forge";
                            Match m = ReTomlId.Match(t);
                            if (m.Success && info.Id.Length == 0) info.Id = m.Groups[1].Value;
                            m = ReTomlName.Match(t);
                            if (m.Success && info.Name.Length == 0) info.Name = m.Groups[1].Value;
                        }
                        else if (low == "mcmod.info")
                        {
                            string t = ReadEntry(e, 256 * 1024);
                            info.Loader = "Forge (старый)";
                            Match m = ReInfoId.Match(t);
                            if (m.Success && info.Id.Length == 0) info.Id = m.Groups[1].Value;
                        }
                    }
                }
            }
            catch { }
            return info;
        }

        private static string ReadEntry(ZipArchiveEntry e, int max)
        {
            try
            {
                using (Stream s = e.Open())
                using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                {
                    char[] buf = new char[max];
                    int got = r.ReadBlock(buf, 0, max);
                    return new string(buf, 0, got);
                }
            }
            catch { return ""; }
        }

        /// <summary>Папки конфигов чит-клиентов внутри папки игры — остаются и после удаления мода.</summary>
        private void CheatFolders(Ctx ctx, string dir)
        {
            string[] subs;
            try { subs = Directory.GetDirectories(dir); }
            catch { return; }
            foreach (string s in subs)
            {
                string name = Path.GetFileName(s);
                McSig.Entry e = McSig.FindFolder(name);
                Sev lvl = e != null ? e.Level : Sig.Worst(Sig.Scan(name));
                if (lvl < Sev.Medium) continue;

                int files = 0;
                DateTime last = DateTime.MinValue;
                foreach (string f in Util.SafeFiles(s, "*", SearchOption.AllDirectories))
                {
                    files++;
                    DateTime m = Util.Modified(f);
                    if (m > last) last = m;
                    if (files > 2000) break;
                }
                if (last == DateTime.MinValue) last = Directory.GetLastWriteTime(s);

                ctx.Add(lvl, "Папка чит-клиента в игре: " + name + (e != null ? " (" + e.Name + ")" : ""),
                    "Полный путь: " + s +
                    "\r\nФайлов внутри: " + files +
                    "\r\nПоследнее изменение: " + Util.Time(last) + " (" + Util.Ago(last) + ")" +
                    "\r\nТакую папку создаёт сам клиент при запуске (настройки, аккаунты, макросы). " +
                    "Она остаётся и после удаления мода — значит, клиент запускали из этой игры.", last);
            }
        }

        // ══════════════════════════════════════════════════════════
        //  Версии и аргументы
        // ══════════════════════════════════════════════════════════

        private static readonly Regex ReMain = new Regex("\"mainClass\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);

        private void Versions(Ctx ctx, string dir)
        {
            string vd = Path.Combine(dir, "versions");
            if (!Directory.Exists(vd)) return;

            StringBuilder sb = new StringBuilder();
            int n = 0;
            try
            {
                foreach (string v in Directory.GetDirectories(vd))
                {
                    string vname = Path.GetFileName(v);

                    // json версии: аргументы JVM и главный класс
                    foreach (string js in Util.SafeFiles(v, "*.json", SearchOption.TopDirectoryOnly))
                    {
                        string t;
                        try { t = File.ReadAllText(js); }
                        catch { continue; }
                        string low = t.ToLowerInvariant();
                        if (low.Contains("-javaagent") || low.Contains("-agentpath") || low.Contains("-agentlib"))
                        {
                            bool authlib = low.Contains("authlib-injector") && !Regex.IsMatch(low, "-javaagent:(?![^\"]*authlib-injector)");
                            ctx.Add(authlib ? Sev.Low : Sev.Critical, "Версия «" + vname + "» запускается с агентом Java",
                                "Файл: " + js +
                                (authlib
                                    ? "\r\nАгент — authlib-injector (вход через сторонний сервер авторизации). Это не чит, но проверьте путь."
                                    : "\r\nВ описание версии вписан -javaagent: при каждом запуске к игре подключается сторонний код. " +
                                      "Так ставят инжект-читы, которых нет в папке mods."), Util.Modified(js));
                        }
                        Match m = ReMain.Match(t);
                        if (m.Success && !McSig.IsKnownMainClass(m.Groups[1].Value))
                            ctx.Add(Sev.High, "Версия «" + vname + "» с нестандартным главным классом",
                                "Файл: " + js + "\r\nmainClass: " + m.Groups[1].Value +
                                "\r\nЧестные версии запускаются через net.minecraft / Fabric / Forge / NeoForge / Quilt. " +
                                "Свой главный класс — признак клиента-сборки (чит-клиенты ставятся как отдельная «версия»).",
                                Util.Modified(js));
                        List<Hit> th = Sig.Scan(t);
                        if (Sig.Worst(th) >= Sev.High)
                            ctx.Add(Sig.Worst(th), "Подозрительное описание версии «" + vname + "»",
                                "Файл: " + js + "\r\nСовпадения: " + Sig.Words(th), Util.Modified(js));
                    }

                    foreach (string j in Util.SafeFiles(v, "*.jar", SearchOption.TopDirectoryOnly))
                    {
                        n++;
                        sb.AppendLine(vname + "\\" + Path.GetFileName(j) +
                            "   " + Util.HumanSize(Util.SizeOf(j)) +
                            "   изменён " + Util.Time(Util.Modified(j)) +
                            "   sha1=" + Util.Sha1(j));

                        // Клиентский jar правили после установки?
                        DateTime cr = Util.Created(j), mo = Util.Modified(j);
                        if (cr != DateTime.MinValue && mo != DateTime.MinValue && (mo - cr).TotalHours > 1)
                            ctx.Add(Sev.High, "Клиентский jar изменяли после установки: " + vname,
                                "Файл: " + j +
                                "\r\nСоздан: " + Util.Time(cr) + "\r\nИзменён: " + Util.Time(mo) +
                                "\r\nВ jar игры вписывали код — так ставят внутренние читы.", mo);

                        // Пакеты чит-клиентов внутри самого jar игры (клиенты-сборки)
                        JarInfo ji = InspectJar(j);
                        foreach (McSig.Entry p in ji.Packages)
                            ctx.Add(p.Level, "В jar версии «" + vname + "» вшит " + p.Name,
                                "Файл: " + j + "\r\nПакет: " + p.Key +
                                "\r\nЧит встроен прямо в игру — это клиент-сборка, а не мод.", mo);

                        List<Hit> hits = Sig.Scan(vname);
                        if (hits.Count > 0)
                        {
                            Sev lvl = Sig.Worst(hits);
                            ctx.Add(lvl, "Версия игры с подозрительным именем: " + vname,
                                "Путь: " + v + "\r\nСовпадения: " + Sig.Words(hits));
                        }
                    }
                }
            }
            catch { }

            if (n > 0)
                ctx.Add(Sev.Info, "Установленные версии игры (" + n + ")", Util.Trunc(sb.ToString(), 8000));
        }

        // ══════════════════════════════════════════════════════════
        //  Логи
        // ══════════════════════════════════════════════════════════

        private static readonly Regex ReLoadedMod = new Regex("^\\s*(?:-|\\|--)\\s+([a-z0-9_.\\-]{2,64})\\s+\\S+", RegexOptions.Compiled | RegexOptions.Multiline);

        private void Logs(Ctx ctx, string dir)
        {
            string ld = Path.Combine(dir, "logs");
            List<string> files = new List<string>();
            if (Directory.Exists(ld))
            {
                files.AddRange(Util.SafeFiles(ld, "*.log", SearchOption.TopDirectoryOnly));
                files.AddRange(Util.SafeFiles(ld, "*.log.gz", SearchOption.TopDirectoryOnly));
            }
            string cd = Path.Combine(dir, "crash-reports");
            if (Directory.Exists(cd))
                files.AddRange(Util.SafeFiles(cd, "*.txt", SearchOption.TopDirectoryOnly));

            int hitsTotal = 0;
            HashSet<string> reportedMods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, LogHit> logHits = new Dictionary<string, LogHit>();
            foreach (string f in files)
            {
                string text = ReadLog(f);
                if (string.IsNullOrEmpty(text)) continue;
                string low = text.ToLowerInvariant();

                // Fabric пишет в лог список ВСЕХ загруженных модов: «Loading 57 mods:» и дальше «- modid версия».
                // Это след, который остаётся, даже если jar после игры удалили.
                int lm = low.IndexOf("loading ", StringComparison.Ordinal);
                if (lm >= 0 && low.IndexOf(" mods:", lm, StringComparison.Ordinal) > 0)
                {
                    foreach (Match m in ReLoadedMod.Matches(text))
                    {
                        string id = m.Groups[1].Value;
                        McSig.Entry e = McSig.FindModId(id);
                        if (e == null) e = McSig.FindModIdPart(id);
                        if (e == null || e.Level < Sev.Medium || !reportedMods.Add(id)) continue;
                        ctx.Add(e.Level, "По логу в игру загружался мод «" + id + "»",
                            "Файл: " + f +
                            "\r\nИзменён: " + Util.Time(Util.Modified(f)) +
                            "\r\nЭто " + e.Name + ". Строка из списка модов, который Fabric пишет при запуске:\r\n" + m.Value.Trim() +
                            "\r\nЕсли сейчас такого jar в mods нет — его удалили после игры.", Util.Modified(f));
                    }
                }

                // Маркеры — построчно, без чата, целым словом. Один маркер в одном файле считается один раз.
                HashSet<string> inThisFile = new HashSet<string>();
                foreach (string raw in text.Split('\n'))
                {
                    if (raw.IndexOf("[CHAT]", StringComparison.Ordinal) >= 0) continue;
                    // Имена текстур из ресурс-паков сервера («scenarios/xray_vision») — не про моды игрока
                    if (raw.IndexOf("sprite", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        raw.IndexOf("textures/", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    string line = raw.ToLowerInvariant().Replace("anti-xray", " ").Replace("antixray", " ").Replace("anti_xray", " ");
                    foreach (string marker in LogMarkers)
                    {
                        if (inThisFile.Contains(marker) || !HasWord(line, marker)) continue;
                        inThisFile.Add(marker);
                        LogHit lh;
                        if (!logHits.TryGetValue(marker, out lh)) { lh = new LogHit(); logHits[marker] = lh; }
                        lh.Files++;
                        DateTime m = Util.Modified(f);
                        if (lh.File == null || m > lh.When) { lh.File = f; lh.When = m; lh.Frag = Util.Trunc(raw.Trim(), 360); }
                    }
                }
            }

            foreach (KeyValuePair<string, LogHit> kv in logHits)
            {
                string marker = kv.Key;
                LogHit lh = kv.Value;
                Sev lvl = Sev.Medium;
                foreach (Hit h in Sig.Scan(marker)) if (h.Level > lvl) lvl = h.Level;
                if (marker.StartsWith("-agent", StringComparison.Ordinal) || marker == "javaagent" || marker == "premain")
                    lvl = lh.Frag.ToLowerInvariant().Contains("authlib-injector") ? Sev.Low : Sev.Critical;
                if (marker == "attach api") lvl = Sev.High;
                hitsTotal++;
                ctx.Add(lvl, "В логах игры: «" + marker + "»" + (lh.Files > 1 ? " (в " + lh.Files + " файлах)" : ""),
                    "Последний файл: " + lh.File +
                    "\r\nИзменён: " + Util.Time(lh.When) +
                    "\r\nСтрока: " + lh.Frag +
                    "\r\nСтроки чата не учитываются — это слово написала сама игра или мод.", lh.When);
            }

            ctx.Add(Sev.Info, "Логи игры проверены",
                "Файлов просмотрено: " + files.Count + "\r\nМаркеров найдено: " + hitsTotal);
        }

        private class LogHit
        {
            public int Files;
            public string File, Frag;
            public DateTime When;
        }

        /// <summary>Слово целиком: по краям не буква и не цифра.</summary>
        private static bool HasWord(string hay, string word)
        {
            int from = 0;
            while (true)
            {
                int i = hay.IndexOf(word, from, StringComparison.Ordinal);
                if (i < 0) return false;
                int end = i + word.Length;
                bool okL = i == 0 || !(char.IsLetterOrDigit(hay[i - 1]) || hay[i - 1] == '_');
                bool okR = end >= hay.Length || !(char.IsLetterOrDigit(hay[end]) || hay[end] == '_');
                if (okL && okR) return true;
                from = i + 1;
            }
        }

        private string ReadLog(string path)
        {
            try
            {
                if (Util.SizeOf(path) > 30L * 1024 * 1024) return "";
                if (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
                {
                    using (FileStream fs = File.OpenRead(path))
                    using (GZipStream gz = new GZipStream(fs, CompressionMode.Decompress))
                    using (StreamReader sr = new StreamReader(gz, Encoding.UTF8))
                        return sr.ReadToEnd();
                }
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch { return ""; }
        }

        private void Profiles(Ctx ctx, string dir)
        {
            string[] names = { "launcher_profiles.json", "launcher_profiles_microsoft_store.json", "launcher.properties", "options.txt", "instance.cfg", "mmc-pack.json" };
            foreach (string n in names)
            {
                string p = Path.Combine(dir, n);
                if (!File.Exists(p)) p = Path.Combine(Path.GetDirectoryName(dir) ?? dir, n);   // instance.cfg у Prism лежит уровнем выше
                if (!File.Exists(p)) continue;
                string text;
                try { text = File.ReadAllText(p); }
                catch { continue; }

                string low = text.ToLowerInvariant();
                if (low.Contains("-javaagent") || low.Contains("-agentpath") || low.Contains("-agentlib") || low.Contains("-noverify"))
                {
                    bool authlib = low.Contains("authlib-injector");
                    ctx.Add(authlib ? Sev.Low : Sev.Critical, "В " + n + " прописан аргумент инжекта",
                        "Файл: " + p + (authlib
                            ? "\r\nПохоже на authlib-injector (сторонняя авторизация) — проверьте, что других агентов нет."
                            : "\r\nВ настройках запуска игры сохранён -javaagent/-agentpath. " +
                              "Игрок настроил постоянный инжект стороннего кода в игру."));
                }

                List<Hit> hits = Sig.Scan(text);
                if (hits.Count > 0)
                {
                    Sev lvl = Sig.Worst(hits);
                    if (lvl >= Sev.Medium)
                        ctx.Add(lvl, "Подозрительное содержимое " + n, "Файл: " + p + "\r\nСовпадения: " + Sig.Words(hits));
                }
            }
        }

        /// <summary>Сверяет удалённые файлы (USN/корзина) с папкой игры.</summary>
        private void DeletedInside(Ctx ctx, string dir)
        {
            List<DeletedFile> inside = new List<DeletedFile>();
            lock (ctx.S.Lock)
            {
                foreach (DeletedFile d in ctx.S.Deleted)
                    if (d.Path.StartsWith(dir, StringComparison.OrdinalIgnoreCase) ||
                        d.Path.IndexOf("\\" + Path.GetFileName(dir) + "\\", StringComparison.OrdinalIgnoreCase) >= 0)
                        inside.Add(d);
            }
            if (inside.Count == 0) return;

            StringBuilder sb = new StringBuilder();
            int mods = 0;
            foreach (DeletedFile d in inside)
            {
                sb.AppendLine(Util.Time(d.When) + "   " + d.Path + "   [" + d.Source + "]");
                if (d.Path.IndexOf("\\mods", StringComparison.OrdinalIgnoreCase) >= 0) mods++;
            }

            ctx.Add(mods > 0 ? Sev.High : Sev.Medium,
                "Из папки игры удаляли файлы (" + inside.Count + ")",
                (mods > 0 ? "Из них " + mods + " — из папки модов.\r\n\r\n" : "") + Util.Trunc(sb.ToString(), 6000));
        }

        private void OtherLaunchers(Ctx ctx)
        {
            List<string> found = new List<string>();
            string[] roots = { Util.Env("APPDATA"), Util.Env("LOCALAPPDATA"), Util.Env("USERPROFILE"), Util.Env("ProgramFiles"), Util.Env("ProgramFiles(x86)") };

            foreach (string r in roots)
            {
                if (string.IsNullOrEmpty(r) || !Directory.Exists(r)) continue;
                string[] subs;
                try { subs = Directory.GetDirectories(r); }
                catch { continue; }
                foreach (string s in subs)
                {
                    string n = Path.GetFileName(s).ToLowerInvariant();
                    foreach (string l in Sig.Launchers)
                        if (n.Contains(l.Replace(" ", "")) || n.Contains(l))
                        {
                            string entry = s + "   (изменена " + Util.Time(Directory.GetLastWriteTime(s)) + ")";
                            if (!found.Contains(entry)) found.Add(entry);
                        }
                }
            }

            if (found.Count > 0)
                ctx.Add(Sev.Low, "Найдены сторонние лаунчеры/клиенты (" + found.Count + ")",
                    "Сами по себе нарушением не являются, но с них часто и ставят читы:\r\n" +
                    string.Join("\r\n", found.ToArray()));
        }
    }
}
