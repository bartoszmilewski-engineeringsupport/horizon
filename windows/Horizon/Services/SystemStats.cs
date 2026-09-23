using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;

namespace Horizon.Services;

public sealed record CoreLoad(string Name, double Percent);

public sealed record DriveUsage(string Name, long UsedBytes, long TotalBytes)
{
    public double Percent => TotalBytes > 0 ? UsedBytes * 100.0 / TotalBytes : 0;
}

/// <summary>One sample of the machine. Every field is optional: a sensor that is not there reads null.</summary>
public sealed record SystemSample
{
    public double? CpuLoad { get; init; }
    public IReadOnlyList<CoreLoad> Cores { get; init; } = [];
    public double? CpuTemperature { get; init; }
    public double? CpuPower { get; init; }
    public string? CpuName { get; init; }

    public double? GpuLoad { get; init; }
    public double? GpuTemperature { get; init; }
    public string? GpuName { get; init; }

    public long MemoryUsedBytes { get; init; }
    public long MemoryTotalBytes { get; init; }
    public double MemoryPercent => MemoryTotalBytes > 0
        ? MemoryUsedBytes * 100.0 / MemoryTotalBytes : 0;

    public double? NetworkDownBytesPerSecond { get; init; }
    public double? NetworkUpBytesPerSecond { get; init; }

    public double? StorageLoad { get; init; }
    public double? StorageTemperature { get; init; }
    public IReadOnlyList<DriveUsage> Drives { get; init; } = [];

    public IReadOnlyList<(string Name, double Rpm)> Fans { get; init; } = [];

    public TimeSpan Uptime { get; init; }
    public int? BatteryPercent { get; init; }
    public bool OnMains { get; init; }

    /// <summary>
    /// Whether anything that needs the kernel driver actually answered. False
    /// means the app is running without the rights to read temperatures, and
    /// the card should say so rather than showing empty dials.
    /// </summary>
    public bool SensorsAvailable { get; init; }
}

/// <summary>
/// The machine, sampled.
///
/// Load, memory, disks and network come from LibreHardwareMonitor, which is
/// also the only practical way to read temperatures, fan speeds and package
/// power on Windows: those live behind model-specific registers and SMBus, and
/// reaching them means a kernel driver. The driver needs administrator rights
/// to install. Without them the library still opens and still reports load and
/// throughput - it is only the thermal sensors that go missing - so nothing
/// here assumes it worked.
/// </summary>
public sealed class SystemStats : IDisposable
{
    /// <summary>
    /// How often each kind of hardware is actually asked, in samples.
    ///
    /// Updating everything once a second costs about twelve per cent of a core
    /// on this machine, and most of it is spent on things that do not change
    /// at that rate: a disk's SMART data and a motherboard's fan controller are
    /// worth reading occasionally, not sixty times a minute.
    /// </summary>
    private static int Every(HardwareType type) => type switch
    {
        HardwareType.Cpu => 1,
        HardwareType.Memory => 1,
        HardwareType.Network => 1,
        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => 2,
        _ => 6,
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);

    private readonly Computer _computer;
    private bool _sensors;
    private int _tick;
    private bool _open;

    /// <param name="sensors">
    /// Whether the user has asked for temperatures, fans and package power.
    /// The setting used to be recorded and then ignored here, so turning it
    /// off changed nothing: the motherboard's controller was still opened and
    /// still read. It now decides what is opened at all.
    /// </param>
    public SystemStats(bool sensors)
    {
        _sensors = sensors;
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            // The motherboard is the piece that needs the kernel driver: its
            // fan controller and thermal sensors sit behind the LPC bus.
            IsMotherboardEnabled = sensors,
            IsStorageEnabled = true,
            IsNetworkEnabled = true,
        };
        try
        {
            _computer.Open();
            _open = true;
        }
        catch (Exception error)
        {
            // No driver, no rights, an unsupported board: the card still has
            // memory, disks, uptime and battery to show.
            Debug.WriteLine($"horizon: hardware monitor unavailable: {error.Message}");
        }
    }

    /// <summary>
    /// Turn the thermal sensors on or off on a sampler that is already open.
    ///
    /// LibreHardwareMonitor adds and removes the motherboard group when this
    /// property changes on an open Computer, which is the supported way round.
    /// Disposing the sampler and building a second one is not: the ring-0
    /// handle is still held, the new Open() fails, and the dashboard loses the
    /// processor, the cores, the graphics and the network along with the
    /// temperatures.
    /// </summary>
    public void SetSensors(bool sensors)
    {
        if (sensors == _sensors) return;
        _sensors = sensors;
        if (!_open) return;

        try
        {
            _computer.IsMotherboardEnabled = sensors;
        }
        catch (Exception error)
        {
            Log.Warn($"could not turn the motherboard sensors {(sensors ? "on" : "off")}: {error.Message}");
        }
    }

    /// <summary>
    /// How long each piece of hardware takes to answer, in milliseconds.
    ///
    /// Exists because the sampler was costing more than the whole of the rest
    /// of the app and guessing which sensor was to blame wasted two rounds.
    /// </summary>
    public IReadOnlyList<(string Name, string Kind, double Milliseconds)> Profile()
    {
        var rows = new List<(string, string, double)>();
        if (!_open) return rows;

        foreach (IHardware hardware in _computer.Hardware)
        {
            var clock = Stopwatch.StartNew();
            try
            {
                hardware.Update();
                foreach (IHardware sub in hardware.SubHardware) sub.Update();
            }
            catch (Exception error)
            {
                Debug.WriteLine($"horizon: {hardware.Name} failed: {error.Message}");
            }
            rows.Add((hardware.Name, hardware.HardwareType.ToString(), clock.Elapsed.TotalMilliseconds));
        }
        return rows;
    }

    public SystemSample Sample()
    {
        var cores = new List<CoreLoad>();
        var fans = new List<(string, double)>();
        double? cpuLoad = null, cpuTemperature = null, cpuPower = null;
        double? gpuLoad = null, gpuTemperature = null;
        double? down = null, up = null;
        double? storageLoad = null, storageTemperature = null;
        string? cpuName = null, gpuName = null;
        bool sensors = false;

        if (_open)
        {
            try
            {
                _tick++;
                foreach (IHardware hardware in _computer.Hardware)
                {
                    if (_tick % Every(hardware.HardwareType) != 0) continue;
                    hardware.Update();
                    foreach (IHardware sub in hardware.SubHardware) sub.Update();
                }

                foreach (IHardware hardware in _computer.Hardware)
                {
                    switch (hardware.HardwareType)
                    {
                        case HardwareType.Cpu:
                            cpuName ??= hardware.Name;
                            Read(hardware, ref cpuLoad, ref cpuTemperature, ref cpuPower, cores);
                            break;

                        case HardwareType.GpuNvidia:
                        case HardwareType.GpuAmd:
                        case HardwareType.GpuIntel:
                            gpuName ??= hardware.Name;
                            foreach (ISensor sensor in hardware.Sensors)
                            {
                                if (sensor.Value is not float value) continue;
                                if (sensor.SensorType == SensorType.Load &&
                                    sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                                    gpuLoad ??= value;
                                else if (sensor.SensorType == SensorType.Temperature)
                                    gpuTemperature ??= value;
                            }
                            break;

                        case HardwareType.Network:
                            foreach (ISensor sensor in hardware.Sensors)
                            {
                                if (sensor.Value is not float value) continue;
                                if (sensor.SensorType != SensorType.Throughput) continue;
                                if (sensor.Name.Contains("Download", StringComparison.OrdinalIgnoreCase))
                                    down = (down ?? 0) + value;
                                else if (sensor.Name.Contains("Upload", StringComparison.OrdinalIgnoreCase))
                                    up = (up ?? 0) + value;
                            }
                            break;

                        case HardwareType.Storage:
                            foreach (ISensor sensor in hardware.Sensors)
                            {
                                if (sensor.Value is not float value) continue;
                                if (sensor.SensorType == SensorType.Load &&
                                    sensor.Name.Contains("Total Activity", StringComparison.OrdinalIgnoreCase))
                                    storageLoad ??= value;
                                else if (sensor.SensorType == SensorType.Temperature)
                                    storageTemperature ??= value;
                            }
                            break;

                        case HardwareType.Motherboard:
                        case HardwareType.SuperIO:
                            foreach (ISensor sensor in hardware.Sensors)
                            {
                                if (sensor.SensorType == SensorType.Fan && sensor.Value is float rpm && rpm > 0)
                                    fans.Add((sensor.Name, rpm));
                            }
                            foreach (IHardware sub in hardware.SubHardware)
                            {
                                foreach (ISensor sensor in sub.Sensors)
                                {
                                    if (sensor.SensorType == SensorType.Fan && sensor.Value is float rpm && rpm > 0)
                                        fans.Add((sensor.Name, rpm));
                                }
                            }
                            break;
                    }
                }
                sensors = cpuTemperature is not null || gpuTemperature is not null || fans.Count > 0;
            }
            catch (Exception error)
            {
                Debug.WriteLine($"horizon: sampling failed: {error.Message}");
            }
        }

        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        long memoryTotal = 0, memoryUsed = 0;
        if (GlobalMemoryStatusEx(ref memory))
        {
            memoryTotal = (long)memory.TotalPhysical;
            memoryUsed = (long)(memory.TotalPhysical - memory.AvailablePhysical);
        }

        // Off means off. The CPU package temperature can arrive through the
        // processor rather than the motherboard, and a user who turned this
        // off should not still be shown a number they said they did not want.
        if (!_sensors)
        {
            cpuTemperature = null;
            cpuPower = null;
            gpuTemperature = null;
            storageTemperature = null;
            sensors = false;
        }

        return new SystemSample
        {
            CpuName = cpuName,
            CpuLoad = cpuLoad,
            Cores = cores,
            CpuTemperature = cpuTemperature,
            CpuPower = cpuPower,
            GpuName = gpuName,
            GpuLoad = gpuLoad,
            GpuTemperature = gpuTemperature,
            MemoryUsedBytes = memoryUsed,
            MemoryTotalBytes = memoryTotal,
            NetworkDownBytesPerSecond = down,
            NetworkUpBytesPerSecond = up,
            StorageLoad = storageLoad,
            StorageTemperature = storageTemperature,
            Drives = CachedDrives(),
            Fans = _sensors ? fans : [],
            Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64),
            BatteryPercent = Battery(out bool mains),
            OnMains = mains,
            SensorsAvailable = sensors,
        };
    }

    private static void Read(IHardware cpu, ref double? load, ref double? temperature,
        ref double? power, List<CoreLoad> cores)
    {
        foreach (ISensor sensor in cpu.Sensors)
        {
            if (sensor.Value is not float value) continue;
            switch (sensor.SensorType)
            {
                case SensorType.Load when sensor.Name.Equals("CPU Total", StringComparison.OrdinalIgnoreCase):
                    load = value;
                    break;
                case SensorType.Load when sensor.Name.StartsWith("CPU Core", StringComparison.OrdinalIgnoreCase):
                    cores.Add(new CoreLoad(sensor.Name, value));
                    break;
                // "CPU Package" is the die as a whole; the per-core readings
                // are noisier and there can be dozens of them.
                case SensorType.Temperature when sensor.Name.Contains("Package", StringComparison.OrdinalIgnoreCase):
                    temperature = value;
                    break;
                case SensorType.Temperature when temperature is null &&
                                                 sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase):
                    temperature = value;
                    break;
                case SensorType.Power when sensor.Name.Contains("Package", StringComparison.OrdinalIgnoreCase):
                    power = value;
                    break;
            }
        }
    }

    private IReadOnlyList<DriveUsage> _drives = [];
    private int _drivesAge = int.MaxValue;

    /// <summary>
    /// Free space, asked for rarely. DriveInfo hits the filesystem, and one of
    /// the drives on this machine is a cloud mount that can take its time
    /// answering - not something to do on every tick for a number that moves
    /// in megabytes per minute.
    /// </summary>
    private IReadOnlyList<DriveUsage> CachedDrives()
    {
        if (_drivesAge++ < 15) return _drives;
        _drivesAge = 0;
        _drives = Drives();
        return _drives;
    }

    private static IReadOnlyList<DriveUsage> Drives()
    {
        var drives = new List<DriveUsage>();
        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
                drives.Add(new DriveUsage(drive.Name.TrimEnd('\\'),
                    drive.TotalSize - drive.TotalFreeSpace, drive.TotalSize));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A drive that vanished between the listing and the question.
        }
        return drives;
    }

    private static int? Battery(out bool onMains)
    {
        System.Windows.Forms.PowerStatus status = System.Windows.Forms.SystemInformation.PowerStatus;
        onMains = status.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
        if (status.BatteryChargeStatus == System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)
            return null;
        return (int)Math.Round(status.BatteryLifePercent * 100);
    }

    public void Dispose()
    {
        if (!_open) return;
        try
        {
            _computer.Close();
        }
        catch (Exception error)
        {
            Debug.WriteLine($"horizon: closing the hardware monitor failed: {error.Message}");
        }
        _open = false;
    }
}
