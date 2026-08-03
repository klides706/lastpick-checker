using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace LastPickChecker
{
    public static class Util
    {
        public static bool IsAdmin()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                WindowsPrincipal p = new WindowsPrincipal(id);
                return p.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        // ---------- строки ----------

        public static string Trunc(string s, int max)
        {
            if (s == null) return "";
            if (s.Length <= max) return s;
            return s.Substring(0, max) + "…";
        }

        public static string Rot13(string s)
        {
            if (s == null) return "";
            char[] a = s.ToCharArray();
            for (int i = 0; i < a.Length; i++)
            {
                char c = a[i];
                if (c >= 'a' && c <= 'z') a[i] = (char)('a' + (c - 'a' + 13) % 26);
                else if (c >= 'A' && c <= 'Z') a[i] = (char)('A' + (c - 'A' + 13) % 26);
            }
            return new string(a);
        }

        public static string HumanSize(long bytes)
        {
            if (bytes < 1024) return bytes + " Б";
            double v = bytes;
            string[] u = { "КБ", "МБ", "ГБ", "ТБ" };
            int i = -1;
            do { v /= 1024.0; i++; } while (v >= 1024 && i < u.Length - 1);
            return v.ToString("0.##", CultureInfo.InvariantCulture) + " " + u[i];
        }

        public static string Time(DateTime t)
        {
            if (t == DateTime.MinValue) return "—";
            return t.ToString("dd.MM.yyyy HH:mm:ss");
        }

        public static string Ago(DateTime t)
        {
            if (t == DateTime.MinValue) return "";
            TimeSpan d = DateTime.Now - t;
            if (d.TotalSeconds < 0) return "в будущем (!)";
            if (d.TotalMinutes < 60) return ((int)d.TotalMinutes) + " мин назад";
            if (d.TotalHours < 48) return ((int)d.TotalHours) + " ч назад";
            return ((int)d.TotalDays) + " дн назад";
        }

        public static DateTime FromFileTime(long ft)
        {
            try
            {
                if (ft <= 0) return DateTime.MinValue;
                return DateTime.FromFileTime(ft);
            }
            catch { return DateTime.MinValue; }
        }

        /// <summary>Достаёт из бинарного блоба все UTF-16LE строки нужной длины.</summary>
        public static List<string> Utf16Strings(byte[] buf, int minLen)
        {
            List<string> res = new List<string>();
            if (buf == null) return res;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i + 1 < buf.Length; i += 2)
            {
                char c = (char)(buf[i] | (buf[i + 1] << 8));
                bool ok = c >= 32 && c != 0xFFFD && !char.IsControl(c);
                if (ok) sb.Append(c);
                else
                {
                    if (sb.Length >= minLen) res.Add(sb.ToString());
                    sb.Length = 0;
                }
            }
            if (sb.Length >= minLen) res.Add(sb.ToString());
            return res;
        }

        public static List<string> AsciiStrings(byte[] buf, int minLen)
        {
            List<string> res = new List<string>();
            if (buf == null) return res;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < buf.Length; i++)
            {
                byte b = buf[i];
                if (b >= 32 && b < 127) sb.Append((char)b);
                else
                {
                    if (sb.Length >= minLen) res.Add(sb.ToString());
                    sb.Length = 0;
                }
            }
            if (sb.Length >= minLen) res.Add(sb.ToString());
            return res;
        }

        // ---------- файлы ----------

        public static string Sha1(string path)
        {
            return Hash(path, "SHA1");
        }

        public static string Sha256(string path)
        {
            return Hash(path, "SHA256");
        }

        private static string Hash(string path, string algo)
        {
            try
            {
                FileInfo fi = new FileInfo(path);
                if (!fi.Exists || fi.Length > 400L * 1024 * 1024) return "";
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (HashAlgorithm h = algo == "SHA1" ? (HashAlgorithm)SHA1.Create() : SHA256.Create())
                {
                    byte[] b = h.ComputeHash(fs);
                    StringBuilder sb = new StringBuilder(b.Length * 2);
                    foreach (byte x in b) sb.Append(x.ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return ""; }
        }

        private static readonly Dictionary<string, bool> TrustCache =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> SignerCache =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Подписан ли файл доверенным издателем. Системные файлы Windows подписаны каталогом,
        /// внутри них сертификата нет — поэтому спрашиваем WinVerifyTrust, а не читаем сертификат.
        /// </summary>
        public static bool IsTrusted(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            lock (TrustCache)
            {
                bool cached;
                if (TrustCache.TryGetValue(path, out cached)) return cached;
            }

            bool ok = false;
            try { if (File.Exists(path)) ok = Native.IsTrustedFile(path); }
            catch { }

            lock (TrustCache) TrustCache[path] = ok;
            return ok;
        }

        /// <summary>
        /// Массовая проверка подписей одним вызовом PowerShell.
        /// Нужна потому, что системные файлы Windows подписаны каталогом безопасности:
        /// WinVerifyTrust по самому файлу их подписи не видит и объявляет неподписанными,
        /// а Get-AuthenticodeSignature каталоги проверяет. Один процесс на сотни файлов.
        /// </summary>
        public static void WarmTrust(IEnumerable<string> paths)
        {
            List<string> todo = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string p in paths)
            {
                if (string.IsNullOrEmpty(p)) continue;
                if (!seen.Add(p)) continue;
                lock (TrustCache) { if (TrustCache.ContainsKey(p)) continue; }
                try { if (!File.Exists(p)) continue; }
                catch { continue; }
                todo.Add(p);
                if (todo.Count >= 800) break;
            }
            if (todo.Count == 0) return;

            string tmp = Path.Combine(Path.GetTempPath(), "lpchk_" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                File.WriteAllLines(tmp, todo.ToArray(), new UTF8Encoding(false));

                string outp = PowerShell(
                    "Get-Content -LiteralPath '" + tmp + "' -Encoding UTF8 | ForEach-Object { " +
                    "$s = Get-AuthenticodeSignature -LiteralPath $_ -ErrorAction SilentlyContinue; " +
                    "$_ + '|' + $s.Status }", 180000);

                foreach (string raw in outp.Split('\n'))
                {
                    string line = raw.TrimEnd('\r', ' ');
                    int bar = line.LastIndexOf('|');
                    if (bar <= 0) continue;
                    string file = line.Substring(0, bar);
                    string status = line.Substring(bar + 1).Trim();
                    lock (TrustCache) TrustCache[file] = status.Equals("Valid", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); }
                catch { }
            }
        }

        /// <summary>Кто подписал файл (CN издателя). Пусто, если подписи нет или она каталожная.</summary>
        public static string Signer(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            lock (SignerCache)
            {
                string cached;
                if (SignerCache.TryGetValue(path, out cached)) return cached;
            }

            string name = "";
            try
            {
                if (File.Exists(path))
                {
                    X509Certificate cert = X509Certificate.CreateFromSignedFile(path);
                    if (cert != null)
                    {
                        X509Certificate2 c2 = new X509Certificate2(cert);
                        name = c2.GetNameInfo(X509NameType.SimpleName, false);
                        if (string.IsNullOrEmpty(name)) name = c2.Subject;
                    }
                }
            }
            catch { }

            lock (SignerCache) SignerCache[path] = name;
            return name;
        }

        /// <summary>Строка о подписи для отчёта.</summary>
        public static string SignatureInfo(string path)
        {
            if (string.IsNullOrEmpty(path)) return "путь неизвестен";
            if (!File.Exists(path)) return "файла нет";
            string s = Signer(path);
            if (!string.IsNullOrEmpty(s)) return s;
            if (IsTrusted(path)) return "подписан каталогом Windows";
            return "НЕТ";
        }

        public static bool LooksMicrosoft(string signer)
        {
            if (string.IsNullOrEmpty(signer)) return false;
            string s = signer.ToLowerInvariant();
            return s.Contains("microsoft") || s.Contains("windows");
        }

        public static IEnumerable<string> SafeFiles(string dir, string mask, SearchOption opt)
        {
            List<string> res = new List<string>();
            try
            {
                if (!Directory.Exists(dir)) return res;
                if (opt == SearchOption.TopDirectoryOnly)
                {
                    res.AddRange(Directory.GetFiles(dir, mask));
                    return res;
                }
                Stack<string> stack = new Stack<string>();
                stack.Push(dir);
                int guard = 0;
                while (stack.Count > 0 && guard++ < 20000)
                {
                    string cur = stack.Pop();
                    try { res.AddRange(Directory.GetFiles(cur, mask)); }
                    catch { }
                    try { foreach (string d in Directory.GetDirectories(cur)) stack.Push(d); }
                    catch { }
                }
            }
            catch { }
            return res;
        }

        public static long SizeOf(string path)
        {
            try { return new FileInfo(path).Length; }
            catch { return 0; }
        }

        public static DateTime Modified(string path)
        {
            try { return File.GetLastWriteTime(path); }
            catch { return DateTime.MinValue; }
        }

        public static DateTime Created(string path)
        {
            try { return File.GetCreationTime(path); }
            catch { return DateTime.MinValue; }
        }

        // ---------- реестр ----------

        public static RegistryKey Open(RegistryHive hive, string path)
        {
            try
            {
                RegistryKey root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                return root.OpenSubKey(path, false);
            }
            catch { return null; }
        }

        public static string Str(RegistryKey key, string name)
        {
            try
            {
                object v = key.GetValue(name);
                return v == null ? "" : v.ToString();
            }
            catch { return ""; }
        }

        public static int Int(RegistryKey key, string name, int def)
        {
            try
            {
                object v = key.GetValue(name);
                if (v == null) return def;
                return Convert.ToInt32(v);
            }
            catch { return def; }
        }

        /// <summary>Время последней записи в ключ реестра (в реестре это единственная «дата»).</summary>
        public static DateTime KeyTime(RegistryKey key)
        {
            try
            {
                int a, b, c, d, e, f, g;
                long ft;
                int rc = Native.RegQueryInfoKeyW(key.Handle, null, IntPtr.Zero, IntPtr.Zero,
                    out a, out b, out c, out d, out e, out f, out g, out ft);
                if (rc != 0) return DateTime.MinValue;
                return DateTime.FromFileTime(ft);
            }
            catch { return DateTime.MinValue; }
        }

        public static byte[] Bin(RegistryKey key, string name)
        {
            try { return key.GetValue(name) as byte[]; }
            catch { return null; }
        }

        /// <summary>
        /// SID'ы ДРУГИХ пользователей из HKEY_USERS. Текущий исключаем — его ветка уже прочитана
        /// через HKCU, иначе каждая находка задваивается.
        /// </summary>
        public static List<string> UserSids()
        {
            List<string> res = new List<string>();
            string mine = "";
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                if (id.User != null) mine = id.User.Value;
            }
            catch { }

            try
            {
                RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64);
                foreach (string n in root.GetSubKeyNames())
                {
                    if (!n.StartsWith("S-1-5-21", StringComparison.Ordinal)) continue;
                    if (n.EndsWith("_Classes", StringComparison.Ordinal)) continue;
                    if (n.Equals(mine, StringComparison.OrdinalIgnoreCase)) continue;
                    res.Add(n);
                }
            }
            catch { }
            return res;
        }

        // ---------- пути устройств ----------

        private static Dictionary<string, string> _devMap;

        /// <summary>\Device\HarddiskVolume3\Windows → C:\Windows</summary>
        public static string DevToDos(string ntPath)
        {
            if (string.IsNullOrEmpty(ntPath)) return ntPath;
            if (_devMap == null)
            {
                _devMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    foreach (DriveInfo d in DriveInfo.GetDrives())
                    {
                        string letter = d.Name.Substring(0, 2); // "C:"
                        StringBuilder sb = new StringBuilder(1024);
                        if (Native.QueryDosDeviceW(letter, sb, sb.Capacity) > 0)
                        {
                            string dev = sb.ToString();
                            if (!_devMap.ContainsKey(dev)) _devMap[dev] = letter;
                        }
                    }
                }
                catch { }
            }
            foreach (KeyValuePair<string, string> kv in _devMap)
            {
                if (ntPath.StartsWith(kv.Key, StringComparison.OrdinalIgnoreCase))
                    return kv.Value + ntPath.Substring(kv.Key.Length);
            }
            // \VOLUME{01d...}\USERS\... из prefetch
            if (ntPath.StartsWith("\\VOLUME{", StringComparison.OrdinalIgnoreCase))
            {
                int p = ntPath.IndexOf('}');
                if (p > 0 && p + 1 < ntPath.Length) return "?:" + ntPath.Substring(p + 1);
            }
            return ntPath;
        }

        // ---------- WMI ----------

        public static List<ManagementObject> Wmi(string query)
        {
            List<ManagementObject> res = new List<ManagementObject>();
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\CIMV2", query))
                using (ManagementObjectCollection c = s.Get())
                    foreach (ManagementObject o in c) res.Add(o);
            }
            catch { }
            return res;
        }

        public static string Prop(ManagementObject o, string name)
        {
            try
            {
                object v = o[name];
                return v == null ? "" : v.ToString();
            }
            catch { return ""; }
        }

        public static DateTime WmiDate(string dmtf)
        {
            try
            {
                if (string.IsNullOrEmpty(dmtf)) return DateTime.MinValue;
                return ManagementDateTimeConverter.ToDateTime(dmtf);
            }
            catch { return DateTime.MinValue; }
        }

        /// <summary>Запускает powershell и отдаёт stdout (для того, что через WMI неудобно).</summary>
        public static string PowerShell(string command, int timeoutMs)
        {
            try
            {
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"" + command.Replace("\"", "\\\"") + "\"";
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi))
                {
                    string outp = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(timeoutMs);
                    return outp;
                }
            }
            catch { return ""; }
        }

        public static string Env(string name)
        {
            try { return Environment.GetEnvironmentVariable(name) ?? ""; }
            catch { return ""; }
        }
    }
}
