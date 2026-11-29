using System.Management;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class SystemInfoService
{
    public Task<IReadOnlyList<SystemSpecItem>> GetSystemSpecsAsync() => Task.Run<IReadOnlyList<SystemSpecItem>>(() =>
    {
        var specs = new List<SystemSpecItem>
        {
            new("Processador", QueryProcessor()),
            new("Placa-mãe / BIOS", QueryMotherboardAndBios()),
            new("Memória RAM", QueryMemory()),
            new("Placa de vídeo", QueryGpu()),
            new("Armazenamento", QueryStorage()),
            new("Sistema operacional", QueryOperatingSystem()),
            new("Rede", QueryNetwork())
        };

        return specs;
    });

    private static string QueryProcessor()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor");
            foreach (ManagementObject obj in searcher.Get())
            {
                string name = obj["Name"]?.ToString()?.Trim() ?? "Desconhecido";
                string cores = obj["NumberOfCores"]?.ToString() ?? "?";
                string threads = obj["NumberOfLogicalProcessors"]?.ToString() ?? "?";
                return $"{name} · {cores}C/{threads}T";
            }
        }
        catch { }

        return "Não identificado";
    }

    private static string QueryMotherboardAndBios()
    {
        string board = "Placa-mãe desconhecida";
        string bios = string.Empty;

        try
        {
            using var boardSearcher = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard");
            foreach (ManagementObject obj in boardSearcher.Get())
            {
                string mfg = obj["Manufacturer"]?.ToString()?.Trim() ?? string.Empty;
                string prod = obj["Product"]?.ToString()?.Trim() ?? string.Empty;
                board = $"{mfg} {prod}".Trim();
                break;
            }
        }
        catch { }

        try
        {
            using var biosSearcher = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion FROM Win32_BIOS");
            foreach (ManagementObject obj in biosSearcher.Get())
            {
                string ver = obj["SMBIOSBIOSVersion"]?.ToString()?.Trim() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(ver))
                    bios = $" · BIOS {ver}";
                break;
            }
        }
        catch { }

        return $"{board}{bios}";
    }

    private static string QueryMemory()
    {
        try
        {
            ulong totalBytes = 0;
            uint speed = 0;
            int slots = 0;

            using var searcher = new ManagementObjectSearcher("SELECT Capacity, Speed, ConfiguredClockSpeed FROM Win32_PhysicalMemory");
            foreach (ManagementObject obj in searcher.Get())
            {
                if (obj["Capacity"] != null && ulong.TryParse(obj["Capacity"].ToString(), out ulong cap))
                    totalBytes += cap;

                if (speed == 0)
                {
                    if (obj["ConfiguredClockSpeed"] != null && uint.TryParse(obj["ConfiguredClockSpeed"].ToString(), out uint cfg))
                        speed = cfg;
                    else if (obj["Speed"] != null && uint.TryParse(obj["Speed"].ToString(), out uint spd))
                        speed = spd;
                }

                slots++;
            }

            if (totalBytes > 0)
            {
                double gb = totalBytes / 1024d / 1024d / 1024d;
                string speedPart = speed > 0 ? $" · {speed} MT/s" : string.Empty;
                string slotPart = slots > 0 ? $" · {slots} módulo(s)" : string.Empty;
                return $"{gb:F0} GB{speedPart}{slotPart}";
            }
        }
        catch { }

        return "Não identificada";
    }

    private static string QueryGpu()
    {
        try
        {
            var gpus = new List<string>();
            using var searcher = new ManagementObjectSearcher("SELECT Name, DriverVersion FROM Win32_VideoController");
            foreach (ManagementObject obj in searcher.Get())
            {
                string name = obj["Name"]?.ToString()?.Trim() ?? string.Empty;
                string driver = obj["DriverVersion"]?.ToString()?.Trim() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(name))
                    gpus.Add(string.IsNullOrWhiteSpace(driver) ? name : $"{name} · Driver {driver}");
            }

            if (gpus.Count > 0)
                return string.Join(" | ", gpus);
        }
        catch { }

        return "Não identificada";
    }

    private static string QueryStorage()
    {
        try
        {
            var disks = new List<string>();
            using var searcher = new ManagementObjectSearcher("SELECT Model, Size, InterfaceType FROM Win32_DiskDrive");
            foreach (ManagementObject obj in searcher.Get())
            {
                string model = obj["Model"]?.ToString()?.Trim() ?? "Disco";
                string iface = obj["InterfaceType"]?.ToString()?.Trim() ?? string.Empty;
                string sizeStr = string.Empty;
                if (obj["Size"] != null && ulong.TryParse(obj["Size"].ToString(), out ulong bytes))
                {
                    double gb = bytes / 1000d / 1000d / 1000d;
                    sizeStr = gb >= 1000 ? $" · {gb / 1000d:F1} TB" : $" · {gb:F0} GB";
                }

                string ifacePart = string.IsNullOrWhiteSpace(iface) ? string.Empty : $" · {iface}";
                disks.Add($"{model}{sizeStr}{ifacePart}");
            }

            if (disks.Count > 0)
                return string.Join(" | ", disks.Take(2));
        }
        catch { }

        return "Não identificado";
    }

    private static string QueryOperatingSystem()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Caption, BuildNumber, OSArchitecture FROM Win32_OperatingSystem");
            foreach (ManagementObject obj in searcher.Get())
            {
                string caption = obj["Caption"]?.ToString()?.Replace("Microsoft ", "").Trim() ?? "Windows";
                string build = obj["BuildNumber"]?.ToString()?.Trim() ?? string.Empty;
                string arch = obj["OSArchitecture"]?.ToString()?.Trim() ?? string.Empty;
                return $"{caption} · Build {build} ({arch})";
            }
        }
        catch { }

        return Environment.OSVersion.VersionString;
    }

    private static string QueryNetwork()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Description, MACAddress FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled = TRUE");
            foreach (ManagementObject obj in searcher.Get())
            {
                string desc = obj["Description"]?.ToString()?.Trim() ?? "Adaptador ativo";
                return desc;
            }
        }
        catch { }

        return "Sem adaptador ativo";
    }
}
