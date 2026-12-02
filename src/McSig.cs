using System;
using System.Collections.Generic;

namespace LastPickChecker
{
    /// <summary>
    /// База признаков именно Minecraft-читов (02.12.2026). В отличие от <see cref="Sig"/> (ключевые слова
    /// в именах файлов), здесь то, что не прячется переименованием jar: id мода в его манифесте, пакеты
    /// классов внутри jar и в памяти игры, папки конфигов, которые клиент создаёт рядом с игрой.
    /// </summary>
    public static class McSig
    {
        public class Entry
        {
            public string Key;
            public string Name;
            public Sev Level;
            public Entry(string key, string name, Sev level) { Key = key; Name = name; Level = level; }
        }

        /// <summary>id мода (fabric.mod.json / mods.toml / mcmod.info) → что это.</summary>
        public static readonly List<Entry> ModIds = new List<Entry>
        {
            new Entry("meteor-client", "Meteor Client", Sev.Critical),
            new Entry("wurst", "Wurst Client", Sev.Critical),
            new Entry("liquidbounce", "LiquidBounce", Sev.Critical),
            new Entry("aristois", "Aristois", Sev.Critical),
            new Entry("bleachhack", "BleachHack", Sev.Critical),
            new Entry("thunderhack", "ThunderHack", Sev.Critical),
            new Entry("rusherhack", "RusherHack", Sev.Critical),
            new Entry("coffee", "Coffee Client", Sev.Critical),
            new Entry("kamiblue", "KAMI Blue", Sev.Critical),
            new Entry("kami", "KAMI", Sev.Critical),
            new Entry("lambda", "Lambda Client", Sev.Critical),
            new Entry("seppuku", "Seppuku", Sev.Critical),
            new Entry("phobos", "Phobos", Sev.Critical),
            new Entry("oyvey", "OyVey", Sev.Critical),
            new Entry("salhack", "SalHack", Sev.Critical),
            new Entry("konas", "Konas", Sev.Critical),
            new Entry("inertia", "Inertia Client", Sev.Critical),
            new Entry("boze", "Boze Client", Sev.Critical),
            new Entry("future", "Future Client", Sev.Critical),
            new Entry("impact", "Impact Client", Sev.Critical),
            new Entry("xaeroplus", "XaeroPlus (метки чужих баз, «новые чанки»)", Sev.High),
            new Entry("baritone", "Baritone (бот-автопилот)", Sev.High),
            new Entry("baritone-meteor", "Baritone (сборка для Meteor)", Sev.Critical),
            new Entry("freecam", "Freecam (камера сквозь стены)", Sev.High),
            new Entry("seedcracker", "SeedCracker (вскрытие сида)", Sev.High),
            new Entry("seedcrackerx", "SeedCrackerX (вскрытие сида)", Sev.High),
            new Entry("tweakeroo", "Tweakeroo (freecam, zoom, «невидимые» блоки)", Sev.Medium),
            new Entry("inventory-profiles-next", "Inventory Profiles Next (автосортировка)", Sev.Low),
        };

        /// <summary>Подстроки в id/имени мода: любой мод с ними — повод разбираться.</summary>
        public static readonly List<Entry> ModIdParts = new List<Entry>
        {
            new Entry("xray", "иксрей", Sev.Critical),
            new Entry("x-ray", "иксрей", Sev.Critical),
            new Entry("killaura", "киллаура", Sev.Critical),
            new Entry("autoclick", "автокликер", Sev.Critical),
            new Entry("triggerbot", "триггербот", Sev.Critical),
            new Entry("aimbot", "аимбот", Sev.Critical),
            new Entry("aimassist", "аим-ассист", Sev.Critical),
            new Entry("chestesp", "подсветка сундуков", Sev.Critical),
            new Entry("playeresp", "подсветка игроков", Sev.Critical),
            new Entry("entityesp", "подсветка существ", Sev.Critical),
            new Entry("oreesp", "подсветка руд", Sev.Critical),
            new Entry("orefinder", "поиск руд", Sev.Critical),
            new Entry("cavefinder", "поиск пещер", Sev.High),
            new Entry("hitbox", "увеличенные хитбоксы", Sev.High),
            new Entry("reach", "удлинённый удар", Sev.Medium),
            new Entry("nofall", "без урона от падения", Sev.Critical),
            new Entry("fullbright", "фуллбрайт", Sev.Medium),
            new Entry("freecam", "freecam", Sev.High),
        };

        /// <summary>Пакеты классов. Ищутся внутри jar (пути вида a/b/c/) и в памяти Java (так же, со слэшами).</summary>
        public static readonly List<Entry> Packages = new List<Entry>
        {
            new Entry("meteordevelopment/meteorclient/", "Meteor Client", Sev.Critical),
            // Не «net/wurstclient/» целиком: там же живёт честный WI Zoom (net/wurstclient/zoom)
            new Entry("net/wurstclient/hacks/", "Wurst Client", Sev.Critical),
            new Entry("net/wurstclient/WurstClient", "Wurst Client", Sev.Critical),
            new Entry("net/ccbluex/liquidbounce/", "LiquidBounce", Sev.Critical),
            new Entry("me/zeroeightsix/kami/", "KAMI", Sev.Critical),
            new Entry("org/kamiblue/", "KAMI Blue", Sev.Critical),
            new Entry("com/lambda/client/", "Lambda Client", Sev.Critical),
            new Entry("me/rigamortis/seppuku/", "Seppuku", Sev.Critical),
            new Entry("me/earth/phobos/", "Phobos", Sev.Critical),
            new Entry("me/alpha432/oyvey/", "OyVey", Sev.Critical),
            new Entry("thunder/hack/", "ThunderHack", Sev.Critical),
            new Entry("org/rusherhack/", "RusherHack", Sev.Critical),
            new Entry("org/bleachhack/", "BleachHack", Sev.Critical),
            new Entry("bleach/hack/", "BleachHack", Sev.Critical),
            new Entry("coffee/client/", "Coffee Client", Sev.Critical),
            new Entry("me/deftware/aristois/", "Aristois", Sev.Critical),
            new Entry("pro/mikey/fabric/xray/", "Advanced XRay", Sev.Critical),
            new Entry("pro/mikey/xray/", "Advanced XRay", Sev.Critical),
            new Entry("baritone/api/", "Baritone", Sev.High),
            new Entry("net/xolt/freecam/", "Freecam", Sev.High),
            new Entry("kaptainwutax/seedcracker/", "SeedCracker", Sev.High),
        };

        /// <summary>
        /// Имена модулей чит-клиентов в памяти игры. Только то, чего нет в ванили и в обычных модах:
        /// «Velocity», «Speed», «Scaffold» намеренно не берём — эти слова есть в любом клиенте.
        /// Регистр важен: ищется ровно так, как имя класса/модуля пишется в коде.
        /// </summary>
        public static readonly List<Entry> MemoryWords = new List<Entry>
        {
            new Entry("KillAura", "модуль KillAura", Sev.Critical),
            new Entry("Killaura", "модуль Killaura", Sev.Critical),
            new Entry("AimAssist", "модуль AimAssist", Sev.Critical),
            new Entry("TriggerBot", "модуль TriggerBot", Sev.Critical),
            new Entry("AutoClicker", "модуль AutoClicker", Sev.Critical),
            new Entry("ChestESP", "модуль ChestESP", Sev.Critical),
            new Entry("PlayerESP", "модуль PlayerESP", Sev.Critical),
            new Entry("CrystalAura", "модуль CrystalAura", Sev.Critical),
            new Entry("AutoTotem", "модуль AutoTotem", Sev.Critical),
            new Entry("ElytraFly", "модуль ElytraFly", Sev.High),
            new Entry("NoFall", "модуль NoFall", Sev.High),
        };

        /// <summary>Папки, которые чит-клиенты создают внутри папки игры (конфиги, аккаунты, макросы).</summary>
        public static readonly List<Entry> GameDirFolders = new List<Entry>
        {
            new Entry("meteor-client", "Meteor Client", Sev.Critical),
            new Entry("wurst", "Wurst Client", Sev.Critical),
            new Entry("liquidbounce", "LiquidBounce", Sev.Critical),
            new Entry("liquidbounce-1.8.9", "LiquidBounce Legacy", Sev.Critical),
            new Entry("thunderhackrecode", "ThunderHack", Sev.Critical),
            new Entry("thunderhack", "ThunderHack", Sev.Critical),
            new Entry("rusherhack", "RusherHack", Sev.Critical),
            new Entry("kamiblue", "KAMI Blue", Sev.Critical),
            new Entry("lambda", "Lambda Client", Sev.Critical),
            new Entry("konas", "Konas", Sev.Critical),
            new Entry("phobos", "Phobos", Sev.Critical),
            new Entry("salhack", "SalHack", Sev.Critical),
            new Entry("seppuku", "Seppuku", Sev.Critical),
            new Entry("impact", "Impact Client", Sev.Critical),
            new Entry("aristois", "Aristois", Sev.Critical),
            new Entry("bleach", "BleachHack", Sev.Critical),
            new Entry("boze", "Boze Client", Sev.Critical),
            new Entry("baritone", "Baritone", Sev.High),
            new Entry("xaeroplus", "XaeroPlus", Sev.High),
            new Entry("seedcracker", "SeedCracker", Sev.High),
        };

        /// <summary>mainClass в versions/*.json, с которыми запускается честная игра.</summary>
        public static readonly string[] KnownMainClasses =
        {
            "net.minecraft.client.main.Main",
            "net.fabricmc.loader.impl.launch.knot.KnotClient",
            "net.fabricmc.loader.launch.knot.KnotClient",
            "org.quiltmc.loader.impl.launch.knot.KnotClient",
            "cpw.mods.bootstraplauncher.BootstrapLauncher",
            "cpw.mods.modlauncher.Launcher",
            "net.minecraft.launchwrapper.Launch",
            "net.neoforged.fml.startup.Client",
            "io.github.zekerzhayard.forgewrapper.installer.Main",
            "net.minecraftforge.bootstrap.ForgeBootstrap",
            "optifine.InstallerFrame"
        };

        public static Entry FindModId(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            string l = id.ToLowerInvariant().Trim();
            foreach (Entry e in ModIds) if (l == e.Key) return e;
            return null;
        }

        public static Entry FindModIdPart(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string l = text.ToLowerInvariant();
            // «antixray», «anti-xray» — это антииксрей, его не трогаем
            l = l.Replace("antixray", " ").Replace("anti-xray", " ").Replace("anti_xray", " ");
            foreach (Entry e in ModIdParts)
            {
                int i = l.IndexOf(e.Key, StringComparison.Ordinal);
                if (i < 0) continue;
                if (e.Key == "reach")
                {
                    // «reach» как часть слова (breach, reachable) не берём
                    bool before = i == 0 || !char.IsLetter(l[i - 1]);
                    bool after = i + 5 >= l.Length || !char.IsLetter(l[i + 5]);
                    if (!before || !after) continue;
                }
                return e;
            }
            return null;
        }

        public static Entry FindFolder(string folderName)
        {
            if (string.IsNullOrEmpty(folderName)) return null;
            string l = folderName.ToLowerInvariant();
            foreach (Entry e in GameDirFolders) if (l == e.Key) return e;
            return null;
        }

        public static bool IsKnownMainClass(string cls)
        {
            if (string.IsNullOrEmpty(cls)) return true;
            foreach (string k in KnownMainClasses) if (cls == k) return true;
            return false;
        }
    }
}
