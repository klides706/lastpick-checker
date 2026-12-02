using System;
using System.Runtime.InteropServices;
using System.Text;

namespace LastPickChecker
{
    public static class Native
    {
        public const uint GENERIC_READ = 0x80000000;
        public const uint FILE_SHARE_READ = 0x00000001;
        public const uint FILE_SHARE_WRITE = 0x00000002;
        public const uint OPEN_EXISTING = 3;
        public static readonly IntPtr INVALID_HANDLE = new IntPtr(-1);

        public const uint FSCTL_QUERY_USN_JOURNAL = 0x000900f4;
        public const uint FSCTL_READ_USN_JOURNAL = 0x000900bb;
        public const uint FSCTL_ENUM_USN_DATA = 0x000900b3;

        public const uint USN_REASON_FILE_DELETE = 0x00000200;
        public const uint USN_REASON_RENAME_OLD_NAME = 0x00001000;
        public const uint USN_REASON_FILE_CREATE = 0x00000100;

        public const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateFileW(string name, uint access, uint share,
            IntPtr sec, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeviceIoControl(IntPtr device, uint code,
            IntPtr inBuf, int inSize, IntPtr outBuf, int outSize, out int returned, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint QueryDosDeviceW(string device, StringBuilder target, int max);

        [StructLayout(LayoutKind.Sequential)]
        public struct USN_JOURNAL_DATA
        {
            public ulong UsnJournalID;
            public long FirstUsn;
            public long NextUsn;
            public long LowestValidUsn;
            public long MaxUsn;
            public ulong MaximumSize;
            public ulong AllocationDelta;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct READ_USN_JOURNAL_DATA
        {
            public long StartUsn;
            public uint ReasonMask;
            public uint ReturnOnlyOnClose;
            public ulong Timeout;
            public ulong BytesToWaitFor;
            public ulong UsnJournalID;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MFT_ENUM_DATA
        {
            public ulong StartFileReferenceNumber;
            public long LowUsn;
            public long HighUsn;
        }

        // --- Сжатие prefetch (MAM / XPRESS_HUFFMAN) ---
        public const ushort COMPRESSION_FORMAT_XPRESS_HUFF = 0x0004;

        [DllImport("ntdll.dll")]
        public static extern int RtlGetCompressionWorkSpaceSize(ushort format,
            out uint bufferWorkSpaceSize, out uint fragmentWorkSpaceSize);

        [DllImport("ntdll.dll")]
        public static extern int RtlDecompressBufferEx(ushort format,
            byte[] uncompressed, int uncompressedSize,
            byte[] compressed, int compressedSize,
            out int finalUncompressedSize, byte[] workSpace);

        // --- Окна ---
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr param);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowTextW(IntPtr hWnd, StringBuilder text, int max);

        [DllImport("user32.dll")]
        public static extern int GetWindowTextLengthW(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessDPIAware();

        // --- Память чужого процесса (JavaMemoryCheck, 02.12.2026) ---
        public const uint PROCESS_QUERY_INFORMATION = 0x0400;
        public const uint PROCESS_VM_READ = 0x0010;
        public const uint MEM_COMMIT = 0x1000;
        public const uint MEM_PRIVATE = 0x20000;
        public const uint MEM_MAPPED = 0x40000;
        public const uint PAGE_NOACCESS = 0x01;
        public const uint PAGE_GUARD = 0x100;

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORY_BASIC_INFORMATION
        {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public IntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr VirtualQueryEx(IntPtr process, IntPtr address, out MEMORY_BASIC_INFORMATION info, IntPtr length);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, IntPtr size, out IntPtr read);

        // --- Тёмная тема окна (MainForm) ---
        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        public static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

        // --- Время последней записи в ключ реестра ---
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int RegQueryInfoKeyW(
            Microsoft.Win32.SafeHandles.SafeRegistryHandle hKey,
            StringBuilder lpClass, IntPtr lpcchClass, IntPtr reserved,
            out int lpcSubKeys, out int lpcbMaxSubKeyLen, out int lpcbMaxClassLen,
            out int lpcValues, out int lpcbMaxValueNameLen, out int lpcbMaxValueLen,
            out int lpcbSecurityDescriptor, out long lpftLastWriteTime);

        // --- Проверка подписи: WinVerifyTrust видит и каталожные подписи Windows,
        //     в отличие от X509Certificate.CreateFromSignedFile ---
        public const uint WTD_UI_NONE = 2;
        public const uint WTD_REVOKE_NONE = 0;
        public const uint WTD_CHOICE_FILE = 1;
        public const uint WTD_STATEACTION_VERIFY = 1;
        public const uint WTD_STATEACTION_CLOSE = 2;
        public const uint WTD_SAFER_FLAG = 0x100;

        [StructLayout(LayoutKind.Sequential)]
        public struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
        public static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid actionId, IntPtr data);

        public static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        /// <summary>true — файл подписан доверенным издателем (в т.ч. через каталог Windows).</summary>
        public static bool IsTrustedFile(string path)
        {
            IntPtr fileInfoPtr = IntPtr.Zero;
            IntPtr dataPtr = IntPtr.Zero;
            try
            {
                WINTRUST_FILE_INFO fi = new WINTRUST_FILE_INFO();
                fi.cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO));
                fi.pcwszFilePath = path;
                fi.hFile = IntPtr.Zero;
                fi.pgKnownSubject = IntPtr.Zero;

                fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
                Marshal.StructureToPtr(fi, fileInfoPtr, false);

                WINTRUST_DATA wd = new WINTRUST_DATA();
                wd.cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA));
                wd.dwUIChoice = WTD_UI_NONE;
                wd.fdwRevocationChecks = WTD_REVOKE_NONE;
                wd.dwUnionChoice = WTD_CHOICE_FILE;
                wd.pFile = fileInfoPtr;
                wd.dwStateAction = WTD_STATEACTION_VERIFY;
                wd.dwProvFlags = WTD_SAFER_FLAG;

                dataPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_DATA)));
                Marshal.StructureToPtr(wd, dataPtr, false);

                int rc = WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, dataPtr);

                // закрываем состояние проверки
                wd = (WINTRUST_DATA)Marshal.PtrToStructure(dataPtr, typeof(WINTRUST_DATA));
                wd.dwStateAction = WTD_STATEACTION_CLOSE;
                Marshal.StructureToPtr(wd, dataPtr, false);
                WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, dataPtr);

                return rc == 0;
            }
            catch { return false; }
            finally
            {
                if (fileInfoPtr != IntPtr.Zero) Marshal.FreeHGlobal(fileInfoPtr);
                if (dataPtr != IntPtr.Zero) Marshal.FreeHGlobal(dataPtr);
            }
        }

        /// <summary>Распаковывает буфер prefetch-файла (заголовок MAM).</summary>
        public static byte[] DecompressMam(byte[] raw)
        {
            if (raw == null || raw.Length < 8) return null;
            if (raw[0] != (byte)'M' || raw[1] != (byte)'A' || raw[2] != (byte)'M') return null;

            int size = BitConverter.ToInt32(raw, 4) & 0x00FFFFFF;
            if (size <= 0 || size > 64 * 1024 * 1024) return null;

            uint bufWs, fragWs;
            if (RtlGetCompressionWorkSpaceSize(COMPRESSION_FORMAT_XPRESS_HUFF, out bufWs, out fragWs) != 0)
                return null;

            byte[] ws = new byte[bufWs];
            byte[] src = new byte[raw.Length - 8];
            Buffer.BlockCopy(raw, 8, src, 0, src.Length);
            byte[] dst = new byte[size];

            int final;
            int st = RtlDecompressBufferEx(COMPRESSION_FORMAT_XPRESS_HUFF,
                dst, dst.Length, src, src.Length, out final, ws);
            if (st != 0) return null;

            if (final < dst.Length)
            {
                byte[] cut = new byte[final];
                Buffer.BlockCopy(dst, 0, cut, 0, final);
                return cut;
            }
            return dst;
        }
    }
}
