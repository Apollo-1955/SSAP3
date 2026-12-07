namespace SSAP3.Core;

/// <summary>
/// Picks one sender among the advertisements that passed <see cref="AdvertisementFilter"/>
/// and sticks with it, so the battery display does not alternate between the user's
/// AirPods and other people's AirPods of the same model nearby (SECURITY_AUDIT.md, S-12).
/// <para>
/// Without the identity resolving key the user's own advertisements cannot be proven, so
/// the lock is a heuristic: it waits <see cref="AcquireWindow"/> to hear the senders in
/// range, takes the one with the strongest smoothed signal, and keeps it until it falls
/// silent for <see cref="SilenceTimeout"/> (AirPods change their random address every few
/// minutes) or another sender is at least <see cref="SwitchMarginDb"/> stronger for
/// <see cref="SwitchHold"/>. An identity-resolved advertisement always takes the lock, and
/// unresolved senders cannot take it back while it is still advertising.
/// </para>
/// <para>
/// Only a sender heard at least <see cref="MinimumSightings"/> times can take the lock.
/// Some nearby devices use a new address for almost every message (seen 2026-12-06), and
/// each of those would otherwise look like a fresh, strong sender.
/// </para>
/// </summary>
public sealed class AdvertisementSenderLock
{
    private const double SmoothingFactor = 0.3;

    private readonly Dictionary<string, Sender> _senders = new(StringComparer.OrdinalIgnoreCase);
    private Sender? _locked;
    private DateTimeOffset? _acquireStartedAt;

    public AdvertisementSenderLock(
        TimeSpan? acquireWindow = null,
        TimeSpan? silenceTimeout = null,
        double switchMarginDb = 8,
        TimeSpan? switchHold = null,
        int minimumSightings = 3)
    {
        AcquireWindow = acquireWindow ?? TimeSpan.FromSeconds(3);
        SilenceTimeout = silenceTimeout ?? TimeSpan.FromSeconds(12);
        SwitchMarginDb = switchMarginDb;
        SwitchHold = switchHold ?? TimeSpan.FromSeconds(10);
        MinimumSightings = minimumSightings;
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumSightings, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(AcquireWindow, TimeSpan.Zero, nameof(acquireWindow));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(SilenceTimeout, TimeSpan.Zero, nameof(silenceTimeout));
        ArgumentOutOfRangeException.ThrowIfLessThan(SwitchHold, TimeSpan.Zero, nameof(switchHold));
        if (!double.IsFinite(switchMarginDb))
        {
            throw new ArgumentOutOfRangeException(nameof(switchMarginDb), "The switch margin must be a finite number.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(switchMarginDb);
    }

    /// <summary>How long to listen before the first lock, so the strongest sender can be found.</summary>
    public TimeSpan AcquireWindow { get; }

    /// <summary>How long the locked sender may stay silent before another sender may take over.</summary>
    public TimeSpan SilenceTimeout { get; }

    /// <summary>How much stronger (dB, smoothed) another sender must be to take the lock.</summary>
    public double SwitchMarginDb { get; }

    /// <summary>How long another sender must stay that much stronger before it takes the lock.</summary>
    public TimeSpan SwitchHold { get; }

    /// <summary>How many advertisements a sender needs before it can take the lock.</summary>
    public int MinimumSightings { get; }

    /// <summary>Address of the sender whose advertisements are shown, or null before the first lock.</summary>
    public string? LockedAddress => _locked?.Address;

    /// <summary>
    /// Established senders (heard at least <see cref="MinimumSightings"/> times within
    /// <see cref="SilenceTimeout"/>) whose advertisements are being ignored.
    /// </summary>
    public int IgnoredSenderCount =>
        _senders.Values.Count(candidate => !ReferenceEquals(candidate, _locked) && candidate.Sightings >= MinimumSightings);

    /// <summary>Forgets every sender, for example when the paired device changes.</summary>
    public void Reset()
    {
        _senders.Clear();
        _locked = null;
        _acquireStartedAt = null;
    }

    /// <summary>
    /// Records an advertisement that passed <see cref="AdvertisementFilter"/> and returns true
    /// when it comes from the locked sender and should be shown.
    /// </summary>
    public bool Offer(AirPodsAdvertisementStatus status, short rssi, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (string.IsNullOrEmpty(status.Address))
        {
            return false;
        }

        var sender = Track(status, rssi, now);
        Prune(now);

        if (status.IsIdentityResolved)
        {
            Lock(sender);
            return true;
        }

        if (_locked is null || !_senders.ContainsKey(_locked.Address))
        {
            _locked = null;
            _acquireStartedAt ??= now;
            if (now - _acquireStartedAt.Value < AcquireWindow)
            {
                return false;
            }

            var strongest = _senders.Values
                .Where(candidate => candidate.Sightings >= MinimumSightings)
                .MaxBy(candidate => candidate.SmoothedRssi);
            if (strongest is null)
            {
                return false;
            }

            Lock(strongest);
            return ReferenceEquals(_locked, sender);
        }

        if (ReferenceEquals(_locked, sender))
        {
            return true;
        }

        if (_locked.IsIdentityResolved || sender.SmoothedRssi < _locked.SmoothedRssi + SwitchMarginDb)
        {
            sender.StrongerSince = null;
            return false;
        }

        sender.StrongerSince ??= now;
        if (now - sender.StrongerSince.Value < SwitchHold || sender.Sightings < MinimumSightings)
        {
            return false;
        }

        Lock(sender);
        return true;
    }

    private Sender Track(AirPodsAdvertisementStatus status, short rssi, DateTimeOffset now)
    {
        if (!_senders.TryGetValue(status.Address, out var sender))
        {
            sender = new Sender(status.Address) { SmoothedRssi = rssi };
            _senders.Add(status.Address, sender);
        }
        else
        {
            sender.SmoothedRssi += SmoothingFactor * (rssi - sender.SmoothedRssi);
            if (now - sender.LastSeen > SwitchHold / 2)
            {
                // A sender that went quiet has not "stayed" stronger; its hold starts again.
                sender.StrongerSince = null;
            }
        }

        sender.LastSeen = now;
        sender.Sightings++;
        sender.IsIdentityResolved |= status.IsIdentityResolved;
        return sender;
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var stale in _senders.Values.Where(candidate => now - candidate.LastSeen > SilenceTimeout).ToList())
        {
            _senders.Remove(stale.Address);
        }
    }

    private void Lock(Sender sender)
    {
        _locked = sender;
        _acquireStartedAt = null;
        foreach (var candidate in _senders.Values)
        {
            candidate.StrongerSince = null;
        }
    }

    private sealed class Sender(string address)
    {
        public string Address { get; } = address;

        public double SmoothedRssi { get; set; }

        public int Sightings { get; set; }

        public DateTimeOffset LastSeen { get; set; }

        public DateTimeOffset? StrongerSince { get; set; }

        public bool IsIdentityResolved { get; set; }
    }
}
