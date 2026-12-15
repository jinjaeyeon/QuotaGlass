using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace QuotaGlass.Services;

internal sealed class LogicalProcessorMonitor : IDisposable
{
    private const uint FormatDouble = 0x00000200;
    private const int CpuSetInfoType = 0;
    private const int CpuSetInfoHeaderSize = 8;
    private const int CpuSetGroupOffset = 12;
    private const int CpuSetProcessorOffset = 14;
    private const int CpuSetEfficiencyOffset = 18;
    private readonly QueryHandle _query;
    private readonly List<ProcessorCounter> _counters = [];
    private bool _hasBaseline;

    public LogicalProcessorMonitor()
    {
        if (PdhOpenQuery(null, 0, out _query) != 0)
        {
            return;
        }

        var classes = ReadEfficiencyClasses();
        var distinctClasses = classes.Values.Distinct().Order().ToArray();
        var index = 0;
        var groups = GetActiveProcessorGroupCount();
        for (ushort group = 0; group < groups; group++)
        {
            var count = GetActiveProcessorCount(group);
            for (var processor = 0u; processor < count; processor++, index++)
            {
                var path = FormattableString.Invariant(
                    $@"\Processor Information({group},{processor})\% Processor Time");
                string? coreType = null;
                if (distinctClasses.Length == 2 &&
                    classes.TryGetValue((group, processor), out var efficiencyClass))
                {
                    coreType = efficiencyClass == distinctClasses[1] ? "P" : "E";
                }

                if (PdhAddEnglishCounter(_query, path, 0, out var counter) == 0)
                {
                    _counters.Add(new ProcessorCounter(index, counter, coreType));
                }
            }
        }
    }

    public LogicalProcessorUsage[] Sample()
    {
        var collected = _counters.Count > 0 && PdhCollectQueryData(_query) == 0;
        var canRead = collected && _hasBaseline;
        _hasBaseline = collected;
        var readings = new LogicalProcessorUsage[_counters.Count];
        for (var i = 0; i < _counters.Count; i++)
        {
            var counter = _counters[i];
            var value = default(CounterValue);
            var valid = canRead &&
                        PdhGetFormattedCounterValue(counter.Handle, FormatDouble, 0, out value) == 0 &&
                        value.Status is 0 or 1 && double.IsFinite(value.Value);
            if (valid)
            {
                counter.LastValue = Math.Clamp(value.Value, 0, 100);
            }
            readings[i] = new LogicalProcessorUsage(
                counter.Index, counter.LastValue, counter.CoreType,
                !valid && counter.LastValue.HasValue);
        }

        return readings;
    }

    private static Dictionary<(ushort Group, uint Processor), byte> ReadEfficiencyClasses()
    {
        var classes = new Dictionary<(ushort, uint), byte>();
        GetSystemCpuSetInformation(0, 0, out var required, 0, 0);
        if (required < CpuSetInfoHeaderSize || required > int.MaxValue)
        {
            return classes;
        }

        var buffer = Marshal.AllocHGlobal((int)required);
        try
        {
            if (!GetSystemCpuSetInformation(buffer, required, out var length, 0, 0) ||
                length > required)
            {
                return classes;
            }

            for (var offset = 0; offset <= (int)length - CpuSetInfoHeaderSize;)
            {
                var record = buffer + offset;
                var size = Marshal.ReadInt32(record);
                if (size < CpuSetInfoHeaderSize || size > (int)length - offset)
                {
                    break;
                }

                if (size > CpuSetEfficiencyOffset && Marshal.ReadInt32(record, 4) == CpuSetInfoType)
                {
                    var group = unchecked((ushort)Marshal.ReadInt16(record, CpuSetGroupOffset));
                    var processor = Marshal.ReadByte(record, CpuSetProcessorOffset);
                    classes[(group, processor)] = Marshal.ReadByte(record, CpuSetEfficiencyOffset);
                }

                offset += size;
            }
            return classes;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose() => _query.Dispose();

    private sealed record ProcessorCounter(int Index, nint Handle, string? CoreType)
    {
        public double? LastValue { get; set; }
    }

    private sealed class QueryHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public QueryHandle() : base(ownsHandle: true)
        {
        }

        protected override bool ReleaseHandle() => PdhCloseQuery(handle) == 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterValue
    {
        public uint Status;
        public double Value;
    }

    [DllImport("kernel32.dll")]
    private static extern ushort GetActiveProcessorGroupCount();

    [DllImport("kernel32.dll")]
    private static extern uint GetActiveProcessorCount(ushort group);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemCpuSetInformation(
        nint information, uint bufferLength, out uint returnedLength, nint process, uint flags);

    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? dataSource, nuint userData, out QueryHandle query);

    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(QueryHandle query, string path, nuint userData, out nint counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(QueryHandle query);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(nint counter, uint format, nint type, out CounterValue value);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);
}

public sealed record LogicalProcessorUsage(
    int Index, double? UsagePercent, string? CoreType = null, bool IsStale = false);
