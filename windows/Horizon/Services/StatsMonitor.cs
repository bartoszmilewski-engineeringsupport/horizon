using System.Windows.Threading;

namespace Horizon.Services;

/// <summary>A short rolling history, for the graphs. Oldest first.</summary>
public sealed class History(int capacity)
{
    private readonly double[] _values = new double[capacity];
    private int _count;
    private int _next;

    public int Capacity => capacity;
    public int Count => _count;

    public void Add(double value)
    {
        _values[_next] = value;
        _next = (_next + 1) % capacity;
        if (_count < capacity) _count++;
    }

    /// <summary>The samples in order, oldest first.</summary>
    public IEnumerable<double> Values()
    {
        int start = _count < capacity ? 0 : _next;
        for (int index = 0; index < _count; index++)
            yield return _values[(start + index) % capacity];
    }

    public double Peak()
    {
        double peak = 0;
        foreach (double value in Values()) peak = Math.Max(peak, value);
        return peak;
    }

    public double Latest => _count == 0 ? 0 : _values[(_next - 1 + capacity) % capacity];

    public void Clear()
    {
        _count = 0;
        _next = 0;
    }
}

/// <summary>
/// One sampler for the whole app, on one clock.
///
/// The tray meters and the stats card both want the same numbers at the same
/// cadence, and asking the hardware twice a second from two places would double
/// the cost for nothing. Whoever needs samples attaches; the timer runs only
/// while at least one of them is listening.
/// </summary>
public sealed class StatsMonitor : IDisposable
{
    private const int HistoryLength = 90;

    private readonly SystemStats _stats = new(sensors: false);
    private readonly DispatcherTimer _timer;
    private int _listeners;

    public StatsMonitor()
    {
        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(App.OnBattery() ? 2.5 : 1),
        };
        _timer.Tick += (_, _) => Poll();
    }

    public SystemSample? Latest { get; private set; }

    /// <summary>
    /// Sample every other second on battery. Nothing on the dashboard changes
    /// meaningfully in one second, and the machine is trying to last the day.
    /// </summary>
    public void SetBatterySaving(bool saving)
    {
        _timer.Interval = TimeSpan.FromSeconds(saving ? 2.5 : 1);
    }

    public History Cpu { get; } = new(HistoryLength);
    public History Memory { get; } = new(HistoryLength);
    public History Down { get; } = new(HistoryLength);
    public History Up { get; } = new(HistoryLength);

    public event Action<SystemSample>? Updated;

    public void Attach()
    {
        _listeners++;
        if (_listeners != 1) return;
        Poll();                 // something to show before the first tick
        _timer.Start();
    }

    public void Detach()
    {
        _listeners = Math.Max(0, _listeners - 1);
        if (_listeners == 0) _timer.Stop();
    }

    /// <summary>Turn the thermal sensors on or off on the running sampler.</summary>
    public void UseSensors(bool sensors) => _stats.SetSensors(sensors);

    /// <summary>Sample once outside the running clock, for a one-off reading.</summary>
    public SystemSample Once() => _stats.Sample();

    private void Poll()
    {
        SystemSample sample = _stats.Sample();
        Latest = sample;

        Cpu.Add(sample.CpuLoad ?? 0);
        Memory.Add(sample.MemoryPercent);
        Down.Add(sample.NetworkDownBytesPerSecond ?? 0);
        Up.Add(sample.NetworkUpBytesPerSecond ?? 0);

        Updated?.Invoke(sample);
    }

    /// <summary>Bytes per second, as a person would say it.</summary>
    public static string Rate(double? bytesPerSecond)
    {
        double value = bytesPerSecond ?? 0;
        if (value < 1024) return $"{value:0} B/s";
        if (value < 1024 * 1024) return $"{value / 1024:0} KB/s";
        return $"{value / 1024 / 1024:0.0} MB/s";
    }

    public static string Size(long bytes)
    {
        double value = bytes;
        if (value < 1024L * 1024 * 1024) return $"{value / 1024 / 1024:0} MB";
        return $"{value / 1024 / 1024 / 1024:0.0} GB";
    }

    public void Dispose()
    {
        _timer.Stop();
        _stats.Dispose();
    }
}
