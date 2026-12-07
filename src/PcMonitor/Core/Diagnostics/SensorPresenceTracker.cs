using PcMonitor.Core;

namespace PcMonitor.Core.Diagnostics;

internal readonly record struct SensorInventoryChange(
    IReadOnlyList<string> Appeared,
    IReadOnlyList<string> Disappeared);

internal sealed class SensorPresenceTracker
{
    private const int StableSnapshotCount = 2;
    private const int TransitionSampleCount = 3;
    private const int StaleSampleCount = 30;
    private readonly Dictionary<string, SensorState> _states = new(StringComparer.Ordinal);
    private Dictionary<string, string>? _candidateInventory;
    private RustSensorPresenceState _nativeState = new();
    private int _stableSnapshots;
    private bool _initialized;
    private bool _nativePolicyFailed;

    internal SensorInventoryChange Observe(IReadOnlyList<SensorReading> readings)
    {
        Dictionary<string, string> current = readings
            .GroupBy(static reading => reading.Id, StringComparer.Ordinal)
            .ToDictionary(
                static group => group.Key,
                static group => Describe(group.First()),
                StringComparer.Ordinal);
        SensorInventoryChange fallback = ObserveManaged(current);

        if (_nativePolicyFailed) return fallback;

        RustSensorDescriptor[] descriptors = current
            .Select(static pair => new RustSensorDescriptor { Id = pair.Key, Name = pair.Value })
            .ToArray();
        if (RustDiagnosticsPolicyBridge.TryObservePresence(_nativeState, descriptors, out RustSensorPresenceResponse? response)
            && response?.State is not null
            && response.Appeared is not null
            && response.Disappeared is not null)
        {
            _nativeState = response.State;
            return new SensorInventoryChange(response.Appeared, response.Disappeared);
        }

        _nativePolicyFailed = true;
        return fallback;
    }

    private SensorInventoryChange ObserveManaged(Dictionary<string, string> current)
    {
        if (!_initialized)
        {
            StabilizeInitialInventory(current);
            return new SensorInventoryChange(Array.Empty<string>(), Array.Empty<string>());
        }

        List<string> appeared = new();
        List<string> disappeared = new();

        foreach ((string id, SensorState state) in _states)
        {
            if (current.TryGetValue(id, out string? name))
            {
                state.Name = name;
                state.MissingSamples = 0;
                if (!state.Present && ++state.PresentSamples >= TransitionSampleCount)
                {
                    state.Present = true;
                    state.PresentSamples = 0;
                    appeared.Add(name);
                }

                continue;
            }

            state.PresentSamples = 0;
            if (++state.MissingSamples >= TransitionSampleCount && state.Present)
            {
                state.Present = false;
                state.MissingSamples = TransitionSampleCount;
                disappeared.Add(state.Name);
            }
        }

        foreach ((string id, string name) in current)
        {
            if (_states.ContainsKey(id)) continue;
            SensorState state = new(name);
            state.PresentSamples = 1;
            _states.Add(id, state);
        }

        foreach (string staleId in _states
                     .Where(static pair => !pair.Value.Present && pair.Value.MissingSamples > StaleSampleCount)
                     .Select(static pair => pair.Key)
                     .ToArray())
        {
            _states.Remove(staleId);
        }

        return new SensorInventoryChange(appeared, disappeared);
    }

    private void StabilizeInitialInventory(Dictionary<string, string> current)
    {
        if (_candidateInventory is not null && InventoriesAreStable(_candidateInventory, current))
        {
            _stableSnapshots++;
        }
        else
        {
            _stableSnapshots = 1;
            _candidateInventory = current;
        }

        _candidateInventory = current;
        if (_stableSnapshots < StableSnapshotCount) return;

        foreach ((string id, string name) in current)
            _states[id] = new SensorState(name) { Present = true };
        _initialized = true;
        _candidateInventory = null;
    }

    private static bool InventoriesAreStable(
        IReadOnlyDictionary<string, string> previous,
        IReadOnlyDictionary<string, string> current)
    {
        int overlap = previous.Keys.Intersect(current.Keys, StringComparer.Ordinal).Count();
        return RustDiagnosticsPolicyBridge.InventoriesAreStable(previous.Count, current.Count, overlap);
    }

    private static string Describe(SensorReading reading) =>
        $"{reading.Hardware} / {reading.SensorName}";

    private sealed class SensorState(string name)
    {
        internal string Name { get; set; } = name;
        internal bool Present { get; set; }
        internal int PresentSamples { get; set; }
        internal int MissingSamples { get; set; }
    }
}
