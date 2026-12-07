namespace SSAP3.Core;

/// <summary>
/// Decides when a live case battery reading should be written to settings.json.
/// <para>
/// The case reports its battery only while its lid is open, so the app keeps the last
/// reading and shows it as "NN%*" after the lid closes. That value used to be saved only
/// when SSAP3 exited cleanly, so a crash, the process being ended, or a reinstall (the
/// installer force-stops SSAP3) lost it and the panel fell back to an older reading.
/// </para>
/// <para>
/// Readings arrive several times a second, so this gate keeps disk writes rare: a reading
/// is saved when its level or charging state differs from the last saved one, and an
/// unchanged reading is saved again at most once per <see cref="RefreshInterval"/> to keep
/// the "last seen" time current. A clock that moves backwards counts as a change.
/// </para>
/// </summary>
public sealed class CaseBatterySaveGate
{
    private int? _savedLevel;
    private bool _savedCharging;
    private DateTimeOffset? _savedAt;

    public CaseBatterySaveGate(TimeSpan? refreshInterval = null)
    {
        RefreshInterval = refreshInterval ?? TimeSpan.FromMinutes(5);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(RefreshInterval, TimeSpan.Zero, nameof(refreshInterval));
    }

    /// <summary>How often an unchanged reading is saved again to refresh its "last seen" time.</summary>
    public TimeSpan RefreshInterval { get; }

    /// <summary>
    /// Returns true when this live reading should be saved now, and records it as the last
    /// saved reading. If the save then fails, the next change or the next refresh retries it.
    /// </summary>
    public bool ShouldSave(int level, bool charging, DateTimeOffset now)
    {
        if (level == _savedLevel &&
            charging == _savedCharging &&
            _savedAt is { } savedAt &&
            now >= savedAt &&
            now - savedAt < RefreshInterval)
        {
            return false;
        }

        _savedLevel = level;
        _savedCharging = charging;
        _savedAt = now;
        return true;
    }
}
