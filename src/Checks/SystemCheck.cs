using System;
using System.Collections.Generic;
using System.Management;
using Microsoft.Win32;

namespace LastPickChecker
{
    /// <summary>Базовые данные о машине. Должен идти первым — остальные проверки берут отсюда дату установки ОС.</summary>
    public class SystemCheck : ICheck
    {
        public string Name { get { return "Система и железо"; } }
        public string Category { get { return "Система"; } }
        public bool NeedsAdmin { get { return false; } }
        public bool NeedsUiThread { get { return false; } }

        public void Run(Ctx ctx)
        {
            string osName = "", osVer = "", install = "", boot = "";
            List<ManagementObject> os = Util.Wmi("SELECT * FROM Win32_OperatingSystem");
            if (os.Count > 0)
            {
                osName = Util.Prop(os[0], "Caption");
                osVer = Util.Prop(os[0], "Version") + " (сборка " + Util.Prop(os[0], "BuildNumber") + ")";
                DateTime i = Util.WmiDate(Util.Prop(os[0], "InstallDate"));
                DateTime b = Util.WmiDate(Util.Prop(os[0], "LastBootUpTime"));
                ctx.S.OsInstall = i;
                ctx.S.BootTime = b;
                install = Util.Time(i) + " (" + Util.Ago(i) + ")";
                boot = Util.Time(b) + " (" + Util.Ago(b) + ")";
            }

            string cpu = "", ram = "", model = "", vendor = "";
            List<ManagementObject> cs = Util.Wmi("SELECT * FROM Win32_ComputerSystem");
            if (cs.Count > 0)
            {
                model = Util.Prop(cs[0], "Model");
                vendor = Util.Prop(cs[0], "Manufacturer");
                long bytes;
                if (long.TryParse(Util.Prop(cs[0], "TotalPhysicalMemory"), out bytes)) ram = Util.HumanSize(bytes);
            }
            List<ManagementObject> pr = Util.Wmi("SELECT Name FROM Win32_Processor");
            if (pr.Count > 0) cpu = Util.Prop(pr[0], "Name");

            ctx.Add(Sev.Info, "Компьютер",
                "Имя ПК: " + Environment.MachineName +
                "\r\nПользователь: " + Environment.UserName +
                "\r\nОС: " + osName + " " + osVer +
                "\r\nУстановлена: " + install +
                "\r\nПоследняя загрузка: " + boot +
                "\r\nЖелезо: " + vendor + " " + model +
                "\r\nCPU: " + cpu + "\r\nОЗУ: " + ram +
                "\r\nВремя ПК сейчас: " + Util.Time(DateTime.Now) + " (" + TimeZone.CurrentTimeZone.StandardName + ")");

            // Свежая система прямо перед проверкой
            if (ctx.S.OsInstall != DateTime.MinValue)
            {
                double days = (DateTime.Now - ctx.S.OsInstall).TotalDays;
                if (days < 3)
                {
                    ctx.Add(Sev.Critical, "Windows переустановлена " + ((int)days) + " дн. назад",
                        "Дата установки: " + Util.Time(ctx.S.OsInstall) + ". Все следы старой системы уничтожены — " +
                        "проверка на удалённые файлы бессмысленна. По регламенту это трактуется как отказ от проверки.");
                    ctx.S.Flag("Windows переустановлена менее 3 суток назад");
                }
                else if (days < 14)
                    ctx.Add(Sev.High, "Свежая установка Windows (" + ((int)days) + " дн.)",
                        "Дата установки: " + Util.Time(ctx.S.OsInstall) + ". Глубина всех артефактов ограничена этой датой.");
            }

            // Виртуалка
            string hw = (vendor + " " + model).ToLowerInvariant();
            if (hw.Contains("vmware") || hw.Contains("virtualbox") || hw.Contains("qemu") ||
                hw.Contains("kvm") || hw.Contains("innotek") || hw.Contains("parallels") || hw.Contains("virtual machine"))
            {
                ctx.Add(Sev.Critical, "Проверка запущена в виртуальной машине",
                    "Обнаружено: " + vendor + " " + model + ". Внутри ВМ отчёт ничего не доказывает — " +
                    "чит может работать на основной системе.");
                ctx.S.Flag("Запуск в виртуальной машине");
            }

            // Целостность кода / тестовый режим
            CodeIntegrity(ctx);

            // Часовой пояс и подкрутка времени
            if (ctx.S.BootTime != DateTime.MinValue && ctx.S.BootTime > DateTime.Now)
                ctx.Add(Sev.High, "Время системы сдвинуто",
                    "Время загрузки в будущем относительно текущего времени — часы переводили.");

            ctx.Add(Sev.Info, "Мониторы",
                "Экранов: " + System.Windows.Forms.Screen.AllScreens.Length +
                "\r\nОбщая область: " + System.Windows.Forms.SystemInformation.VirtualScreen);
        }

        private void CodeIntegrity(Ctx ctx)
        {
            string bcd = Util.PowerShell("bcdedit /enum {current} | Out-String", 8000);
            if (!string.IsNullOrEmpty(bcd))
            {
                string b = bcd.ToLowerInvariant();
                if (b.Contains("testsigning") && b.Contains("yes"))
                {
                    ctx.Add(Sev.Critical, "Включён режим тестовой подписи драйверов",
                        "testsigning = Yes. В этом режиме грузятся неподписанные драйверы — так ставят драйверные читы.");
                    ctx.S.Flag("Test signing включён");
                }
                if (b.Contains("nointegritychecks") && b.Contains("yes"))
                {
                    ctx.Add(Sev.Critical, "Отключена проверка целостности драйверов",
                        "nointegritychecks = Yes — защита ядра выключена.");
                    ctx.S.Flag("Проверка целостности драйверов отключена");
                }
                if (b.Contains("debug") && b.Contains("yes"))
                    ctx.Add(Sev.High, "Включена отладка ядра", "В загрузчике активен debug — к системе можно подключить отладчик.");
                if (b.Contains("hypervisorlaunchtype") && b.Contains("off"))
                    ctx.Add(Sev.Low, "Гипервизор отключён", "hypervisorlaunchtype = Off (часто выключают ради FPS, но и ради обхода защиты).");
            }

            RegistryKey sb = Util.Open(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
            if (sb != null)
                using (sb)
                {
                    int v = Util.Int(sb, "UEFISecureBootEnabled", -1);
                    if (v == 0) ctx.Add(Sev.Low, "Secure Boot выключен", "Само по себе не нарушение, но снимает барьер для драйверных читов.");
                }
        }
    }
}
