using System;
using System.Collections.Generic;
using System.IO;
using System.Management;
using System.Text;
using Microsoft.Win32;

namespace LastPickChecker
{
    /// <summary>Драйверы ядра — уровень, на котором работают самые серьёзные читы.</summary>
    public class DriverCheck : ICheck
    {
        public string Name { get { return "Драйверы ядра"; } }
        public string Category { get { return "Сейчас в системе"; } }
        public bool NeedsAdmin { get { return true; } }
        public bool NeedsUiThread { get { return false; } }

        public void Run(Ctx ctx)
        {
            List<ManagementObject> drv = Util.Wmi("SELECT Name, DisplayName, PathName, State, Started FROM Win32_SystemDriver");
            int total = 0, flagged = 0, running = 0;

            // Подписи всех драйверов проверяем одним заходом — поштучно это минуты
            List<string> allPaths = new List<string>();
            foreach (ManagementObject d in drv) allPaths.Add(Expand(Util.Prop(d, "PathName")));
            ctx.Say("проверка подписей драйверов (" + allPaths.Count + ")");
            Util.WarmTrust(allPaths);

            foreach (ManagementObject d in drv)
            {
                total++;
                string name = Util.Prop(d, "Name");
                string disp = Util.Prop(d, "DisplayName");
                string path = Util.Prop(d, "PathName");
                string state = Util.Prop(d, "State");
                bool on = state == "Running";
                if (on) running++;

                string real = Expand(path);
                List<Hit> hits = Sig.Scan(name + " " + disp + " " + path);

                bool inSystem = !string.IsNullOrEmpty(real) &&
                    real.StartsWith(Path.Combine(Util.Env("SystemRoot"), "System32"), StringComparison.OrdinalIgnoreCase);
                bool exists = !string.IsNullOrEmpty(real) && File.Exists(real);
                bool noSig = exists && !Util.IsTrusted(real);
                bool missing = !string.IsNullOrEmpty(real) && !exists;

                Sev lvl = Sev.Info;
                foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;

                string note = "";
                if (hits.Count > 0) note += "Совпадения: " + Sig.Words(hits) + "\r\n";
                if (!inSystem && !string.IsNullOrEmpty(real) && on)
                {
                    note += "Драйвер загружен НЕ из System32 — так грузят самодельные драйверы.\r\n";
                    if (lvl < Sev.High) lvl = Sev.High;
                }
                if (noSig)
                {
                    note += "Файл драйвера без цифровой подписи.\r\n";
                    if (lvl < Sev.High) lvl = Sev.High;
                }
                if (missing && on)
                {
                    note += "Драйвер работает, но его файла на диске уже нет — характерный след загрузчика чит-драйвера.\r\n";
                    lvl = Sev.Critical;
                }
                if (Sig.IsShadyLocation(real))
                {
                    note += "Путь во временной папке / Загрузках.\r\n";
                    if (lvl < Sev.Critical) lvl = Sev.Critical;
                }

                if (lvl <= Sev.Info) continue;
                flagged++;
                ctx.Add(lvl, "Драйвер: " + name + (on ? " (работает)" : " (остановлен)"),
                    "Описание: " + disp +
                    "\r\nФайл: " + real +
                    "\r\nПодпись: " + Util.SignatureInfo(real) +
                    "\r\n" + note.Trim());
            }

            ctx.Add(Sev.Info, "Сводка драйверов",
                "Всего: " + total + "\r\nРаботает: " + running + "\r\nПомечено: " + flagged);
        }

        private string Expand(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            string s = p;
            if (s.StartsWith("\\??\\", StringComparison.Ordinal)) s = s.Substring(4);
            if (s.StartsWith("\\SystemRoot\\", StringComparison.OrdinalIgnoreCase))
                s = Path.Combine(Util.Env("SystemRoot"), s.Substring(12));
            else if (s.StartsWith("System32\\", StringComparison.OrdinalIgnoreCase))
                s = Path.Combine(Util.Env("SystemRoot"), s);
            else if (s.StartsWith("\\Device\\", StringComparison.OrdinalIgnoreCase))
                s = Util.DevToDos(s);
            return Environment.ExpandEnvironmentVariables(s);
        }
    }

    /// <summary>История USB и устройства ввода — ловушка на аппаратные макросы и «второй ПК».</summary>
    public class UsbCheck : ICheck
    {
        public string Name { get { return "USB-история и устройства ввода"; } }
        public string Category { get { return "Железо" ; } }
        public bool NeedsAdmin { get { return true; } }
        public bool NeedsUiThread { get { return false; } }

        public void Run(Ctx ctx)
        {
            UsbStor(ctx);
            Devices(ctx);
        }

        private void UsbStor(Ctx ctx)
        {
            RegistryKey root = Util.Open(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Enum\USBSTOR");
            if (root == null) return;

            StringBuilder sb = new StringBuilder();
            int n = 0;
            using (root)
            {
                foreach (string dev in root.GetSubKeyNames())
                {
                    RegistryKey dk = null;
                    try { dk = root.OpenSubKey(dev, false); }
                    catch { }
                    if (dk == null) continue;

                    using (dk)
                    {
                        foreach (string serial in dk.GetSubKeyNames())
                        {
                            RegistryKey sk = null;
                            try { sk = dk.OpenSubKey(serial, false); }
                            catch { }
                            if (sk == null) continue;

                            using (sk)
                            {
                                n++;
                                string friendly = Util.Str(sk, "FriendlyName");
                                DateTime last = DeviceTime(sk, "0066");
                                DateTime first = DeviceTime(sk, "0064");
                                sb.AppendLine(dev + "   " + friendly +
                                    "   первое подключение: " + Util.Time(first) +
                                    "   последнее: " + Util.Time(last));

                                List<Hit> hits = Sig.Scan(dev + " " + friendly);
                                if (hits.Count == 0) continue;
                                Sev lvl = Sev.Info;
                                foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                                ctx.Add(lvl, "USB-накопитель: " + friendly,
                                    "ID: " + dev + "\r\nСерийный: " + serial +
                                    "\r\nПоследнее подключение: " + Util.Time(last) +
                                    "\r\nСовпадения: " + Sig.Words(hits), last);
                            }
                        }
                    }
                }
            }

            if (n > 0)
                ctx.Add(Sev.Info, "История USB-накопителей (" + n + ")", Util.Trunc(sb.ToString(), 6000));
        }

        private DateTime DeviceTime(RegistryKey sk, string valueName)
        {
            try
            {
                RegistryKey props = sk.OpenSubKey(@"Properties\{83da6326-97a6-4088-9453-a1923f573b29}\" + valueName, false);
                if (props == null) return DateTime.MinValue;
                using (props)
                {
                    byte[] b = Util.Bin(props, "");
                    if (b == null || b.Length < 8) return DateTime.MinValue;
                    return Util.FromFileTime(BitConverter.ToInt64(b, 0));
                }
            }
            catch { return DateTime.MinValue; }
        }

        private void Devices(Ctx ctx)
        {
            List<ManagementObject> dev = Util.Wmi("SELECT Name, DeviceID, Description, Manufacturer FROM Win32_PnPEntity");
            StringBuilder hid = new StringBuilder();
            int n = 0, flagged = 0;

            foreach (ManagementObject d in dev)
            {
                string name = Util.Prop(d, "Name");
                string id = Util.Prop(d, "DeviceID");
                string man = Util.Prop(d, "Manufacturer");
                string all = name + " " + id + " " + man;

                bool input = id.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase)
                          || id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase);
                if (input)
                {
                    n++;
                    hid.AppendLine(name + "   [" + man + "]   " + id);
                }

                List<Hit> hits = Sig.Scan(all);
                if (hits.Count == 0) continue;
                Sev lvl = Sev.Info;
                foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                if (lvl < Sev.Medium) continue;

                flagged++;
                ctx.Add(lvl, "Устройство: " + name,
                    "ID: " + id + "\r\nПроизводитель: " + man +
                    "\r\nСовпадения: " + Sig.Words(hits) +
                    "\r\nТакие платы программируют как «мышь», которая сама кликает.");
            }

            ctx.Add(Sev.Info, "Устройства ввода и USB (" + n + ")",
                "Помечено: " + flagged + "\r\n\r\n" + Util.Trunc(hid.ToString(), 8000));
        }
    }

    /// <summary>Автозагрузка и задания планировщика.</summary>
    public class StartupCheck : ICheck
    {
        public string Name { get { return "Автозагрузка и планировщик"; } }
        public string Category { get { return "Система"; } }
        public bool NeedsAdmin { get { return false; } }
        public bool NeedsUiThread { get { return false; } }

        public void Run(Ctx ctx)
        {
            string[][] keys = {
                new string[]{"HKCU", @"Software\Microsoft\Windows\CurrentVersion\Run"},
                new string[]{"HKCU", @"Software\Microsoft\Windows\CurrentVersion\RunOnce"},
                new string[]{"HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"},
                new string[]{"HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce"},
                new string[]{"HKLM", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"}
            };

            StringBuilder all = new StringBuilder();
            foreach (string[] kv in keys)
            {
                RegistryKey k = kv[0] == "HKCU"
                    ? Util.Open(RegistryHive.CurrentUser, kv[1])
                    : Util.Open(RegistryHive.LocalMachine, kv[1]);
                if (k == null) continue;

                using (k)
                {
                    foreach (string n in k.GetValueNames())
                    {
                        string v = Util.Str(k, n);
                        all.AppendLine(kv[0] + "\\" + kv[1] + "   " + n + " = " + v);

                        List<Hit> hits = Sig.Scan(n + " " + v);
                        if (hits.Count == 0) continue;
                        Sev lvl = Sev.Info;
                        foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                        ctx.Add(lvl, "Автозагрузка: " + n,
                            "Команда: " + v + "\r\nВетка: " + kv[0] + "\\" + kv[1] +
                            "\r\nСовпадения: " + Sig.Words(hits));
                    }
                }
            }

            // Папки автозагрузки
            string[] folders = {
                Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)
            };
            foreach (string f in folders)
            {
                if (string.IsNullOrEmpty(f) || !Directory.Exists(f)) continue;
                foreach (string file in Util.SafeFiles(f, "*", SearchOption.TopDirectoryOnly))
                {
                    all.AppendLine("Папка автозагрузки: " + file);
                    List<Hit> hits = Sig.Scan(file);
                    if (hits.Count == 0) continue;
                    Sev lvl = Sev.Info;
                    foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                    ctx.Add(lvl, "В автозагрузке: " + Path.GetFileName(file),
                        "Путь: " + file + "\r\nСовпадения: " + Sig.Words(hits));
                }
            }

            ctx.Add(Sev.Info, "Автозагрузка", Util.Trunc(all.ToString(), 6000));

            // Планировщик
            string tasks = Util.PowerShell(
                "Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.State -ne 'Disabled' } | " +
                "ForEach-Object { $a = ($_.Actions | ForEach-Object { $_.Execute }) -join ' | '; " +
                "$_.TaskPath + $_.TaskName + ' -> ' + $a }", 30000);

            if (!string.IsNullOrEmpty(tasks))
            {
                int flagged = 0;
                foreach (string raw in tasks.Split('\n'))
                {
                    string line = raw.Trim();
                    if (line.Length == 0) continue;
                    if (line.StartsWith("\\Microsoft\\", StringComparison.OrdinalIgnoreCase)) continue;

                    List<Hit> hits = Sig.Scan(line);
                    if (hits.Count == 0) continue;
                    Sev lvl = Sev.Info;
                    foreach (Hit h in hits) if (h.Level > lvl) lvl = h.Level;
                    if (lvl < Sev.Medium) continue;
                    flagged++;
                    ctx.Add(lvl, "Задание планировщика: " + Util.Trunc(line, 110),
                        "Совпадения: " + Sig.Words(hits));
                }
                ctx.Add(Sev.Info, "Задания планировщика", "Помечено: " + flagged + "\r\n\r\n" + Util.Trunc(tasks, 6000));
            }
        }
    }
}
