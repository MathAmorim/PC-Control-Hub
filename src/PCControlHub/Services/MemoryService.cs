using System.Diagnostics;
using System.Runtime.InteropServices;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class MemoryService
{
    private const int SystemMemoryListInformation = 80;
    private const int MemoryPurgeStandbyList = 4;
    private const uint SePrivilegeEnabled = 0x00000002;
    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint TokenQuery = 0x0008;

    private readonly AuditLoggerService _logger;

    public MemoryService(AuditLoggerService logger)
    {
        _logger = logger;
    }

    public MemorySnapshot GetSnapshot()
    {
        var memStatus = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref memStatus))
            return new MemorySnapshot(0, 0, 0, 0);

        ulong total = memStatus.ullTotalPhys;
        ulong available = memStatus.ullAvailPhys;
        ulong used = total >= available ? total - available : 0;

        ulong standby = QueryStandbyBytes();
        if (standby == 0 && GetPerformanceInfo(out var perfInfo, (uint)Marshal.SizeOf<PERFORMANCE_INFORMATION>()))
        {
            ulong pageSize = perfInfo.PageSize.ToUInt64();
            ulong cacheBytes = perfInfo.SystemCache.ToUInt64() * pageSize;
            standby = Math.Min(cacheBytes, available);
        }

        return new MemorySnapshot(total, available, used, standby);
    }

    public Task<(bool Success, ulong FreedBytes, string Message)> PurgeStandbyListAsync() => Task.Run(() =>
    {
        var before = GetSnapshot();

        if (!EnablePrivilege("SeProfileSingleProcessPrivilege"))
        {
            return (false, 0UL, "Não foi possível habilitar o privilégio SeProfileSingleProcessPrivilege. Execute como Administrador.");
        }

        int command = MemoryPurgeStandbyList;
        IntPtr ptr = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            Marshal.WriteInt32(ptr, command);
            int ntStatus = NtSetSystemInformation(SystemMemoryListInformation, ptr, sizeof(int));
            if (ntStatus != 0)
            {
                return (false, 0UL, $"NtSetSystemInformation retornou NTSTATUS 0x{ntStatus:X8}.");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }

        var after = GetSnapshot();
        ulong freed = before.StandbyBytes > after.StandbyBytes ? before.StandbyBytes - after.StandbyBytes : 0;
        double freedMb = freed / 1024d / 1024d;

        _logger.RecordAction(
            "Memória RAM",
            "Limpeza da lista de memória standby",
            previousValue: $"{before.StandbyGb:F2} GB em standby",
            newValue: $"{after.StandbyGb:F2} GB em standby ({freedMb:F0} MB liberados)");

        return (true, freed, $"Standby RAM limpa com sucesso ({freedMb:F0} MB liberados).");
    });

    private static ulong QueryStandbyBytes()
    {
        int size = Marshal.SizeOf<SYSTEM_MEMORY_LIST_INFORMATION>();
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            int status = NtQuerySystemInformation(SystemMemoryListInformation, ptr, size, out _);
            if (status != 0) return 0;

            var info = Marshal.PtrToStructure<SYSTEM_MEMORY_LIST_INFORMATION>(ptr);
            ulong standbyPages = 0;
            if (info.PageCountByPriority != null)
            {
                foreach (var p in info.PageCountByPriority)
                    standbyPages += p.ToUInt64();
            }

            return standbyPages * (ulong)Environment.SystemPageSize;
        }
        catch
        {
            return 0;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    private static bool EnablePrivilege(string privilegeName)
    {
        if (!OpenProcessToken(Process.GetCurrentProcess().Handle, TokenAdjustPrivileges | TokenQuery, out IntPtr tokenHandle))
            return false;

        try
        {
            if (!LookupPrivilegeValue(null, privilegeName, out LUID luid))
                return false;

            var tp = new TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = SePrivilegeEnabled
            };

            return AdjustTokenPrivileges(tokenHandle, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero)
                   && Marshal.GetLastWin32Error() == 0;
        }
        finally
        {
            CloseHandle(tokenHandle);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PERFORMANCE_INFORMATION
    {
        public uint cb;
        public UIntPtr CommitTotal;
        public UIntPtr CommitLimit;
        public UIntPtr CommitPeak;
        public UIntPtr PhysicalTotal;
        public UIntPtr PhysicalAvailable;
        public UIntPtr SystemCache;
        public UIntPtr KernelTotal;
        public UIntPtr KernelPaged;
        public UIntPtr KernelNonpaged;
        public UIntPtr PageSize;
        public uint HandleCount;
        public uint ProcessCount;
        public uint ThreadCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_MEMORY_LIST_INFORMATION
    {
        public UIntPtr ZeroPageCount;
        public UIntPtr FreePageCount;
        public UIntPtr ModifiedPageCount;
        public UIntPtr ModifiedNoWritePageCount;
        public UIntPtr BadPageCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public UIntPtr[] PageCountByPriority;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public UIntPtr[] RepurposedPagesByPriority;
        public UIntPtr ModifiedPageCountPageFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_PRIVILEGES
    {
        public uint PrivilegeCount;
        public LUID Luid;
        public uint Attributes;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION pPerformanceInformation, uint cb);

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int systemInformationClass, IntPtr systemInformation, int systemInformationLength, out int returnLength);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int systemInformationClass, IntPtr systemInformation, int systemInformationLength);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupPrivilegeValue(string? lpSystemName, string lpName, out LUID lpLuid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustTokenPrivileges(IntPtr tokenHandle, [MarshalAs(UnmanagedType.Bool)] bool disableAllPrivileges, ref TOKEN_PRIVILEGES newState, uint bufferLength, IntPtr previousState, IntPtr returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
