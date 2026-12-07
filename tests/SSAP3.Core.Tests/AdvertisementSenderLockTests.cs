using SSAP3.Core;

namespace SSAP3.Core.Tests;

public class AdvertisementSenderLockTests
{
    private const string Own = "02:00:00:00:00:0A";
    private const string Neighbour = "02:00:00:00:00:0B";
    private const string OwnRotated = "02:00:00:00:00:0C";
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 21, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Waits_for_the_acquire_window_then_locks_onto_the_strongest_sender()
    {
        var senderLock = new AdvertisementSenderLock();

        Assert.False(senderLock.Offer(Status(Neighbour, 70), -66, At(0)));
        Assert.False(senderLock.Offer(Status(Own, 80), -48, At(1)));
        Assert.False(senderLock.Offer(Status(Neighbour, 70), -65, At(1.5)));
        Assert.False(senderLock.Offer(Status(Own, 80), -49, At(2)));
        Assert.False(senderLock.Offer(Status(Neighbour, 70), -66, At(2.5)));
        Assert.Null(senderLock.LockedAddress);

        Assert.True(senderLock.Offer(Status(Own, 80), -50, At(3.2)));
        Assert.Equal(Own, senderLock.LockedAddress);
        Assert.False(senderLock.Offer(Status(Neighbour, 70), -64, At(3.5)));
        Assert.Equal(1, senderLock.IgnoredSenderCount);
    }

    [Fact]
    public void Interleaved_nearby_pair_never_changes_the_shown_values()
    {
        // Shaped like the 2026-12-06 capture: the user's pair near −50 dBm, another
        // AirPods Pro 3 near −65 dBm, both passing the model and RSSI filter.
        var senderLock = new AdvertisementSenderLock();
        var shown = new List<int?>();
        for (var tenth = 0; tenth < 300; tenth++)
        {
            var seconds = tenth / 10.0;
            if (tenth % 10 == 0 && senderLock.Offer(Status(Own, 80), (short)(-50 + (tenth / 10 % 3)), At(seconds)))
            {
                shown.Add(80);
            }

            if (tenth % 20 == 5 && senderLock.Offer(Status(Neighbour, 70), (short)(-62 - (tenth / 20 % 5)), At(seconds)))
            {
                shown.Add(70);
            }
        }

        Assert.NotEmpty(shown);
        Assert.All(shown, level => Assert.Equal(80, level));
    }

    [Fact]
    public void Follows_the_strongest_sender_after_the_locked_address_falls_silent()
    {
        var senderLock = new AdvertisementSenderLock();
        senderLock.Offer(Status(Own, 80), -50, At(0));
        senderLock.Offer(Status(Neighbour, 70), -64, At(0.5));
        senderLock.Offer(Status(Own, 80), -50, At(1));
        senderLock.Offer(Status(Own, 80), -50, At(2));
        Assert.True(senderLock.Offer(Status(Own, 80), -50, At(3)));

        // The user's AirPods change their random address at t = 10 s.
        for (var second = 4; second <= 10; second++)
        {
            Assert.True(senderLock.Offer(Status(Own, 80), -50, At(second)));
        }

        var firstShownRotated = (double?)null;
        for (var tenth = 105; tenth <= 400; tenth += 5)
        {
            var seconds = tenth / 10.0;
            Assert.False(senderLock.Offer(Status(Neighbour, 70), -64, At(seconds)));
            if (senderLock.Offer(Status(OwnRotated, 80), -49, At(seconds + 0.1)) && firstShownRotated is null)
            {
                firstShownRotated = seconds;
            }
        }

        Assert.Equal(OwnRotated, senderLock.LockedAddress);
        Assert.NotNull(firstShownRotated);
        Assert.InRange(firstShownRotated!.Value, 22, 26); // 12 s silence + 3 s acquire after t = 10 s.
    }

    [Fact]
    public void Takes_over_only_when_another_sender_stays_clearly_stronger()
    {
        var senderLock = new AdvertisementSenderLock();
        for (var second = 0; second <= 2; second++)
        {
            Assert.False(senderLock.Offer(Status(Neighbour, 70), -66, At(second)));
        }

        Assert.True(senderLock.Offer(Status(Neighbour, 70), -66, At(3)));

        // A strong 3 s burst from another sender (t = 4..6 s) does not move the lock; a sender
        // that then stays 20 dB stronger from t = 20 s takes over after the 10 s hold.
        var tookOverAt = (double?)null;
        for (var second = 4; second <= 40; second++)
        {
            if (second is <= 6 or >= 20)
            {
                var shown = senderLock.Offer(Status(Own, 80), second <= 6 ? (short)-42 : (short)-46, At(second));
                Assert.False(shown && second <= 6);
                if (shown && tookOverAt is null)
                {
                    tookOverAt = second;
                }
            }

            var neighbourShown = senderLock.Offer(Status(Neighbour, 70), -66, At(second + 0.5));
            Assert.Equal(tookOverAt is null, neighbourShown);
        }

        Assert.Equal(Own, senderLock.LockedAddress);
        Assert.NotNull(tookOverAt);
        Assert.InRange(tookOverAt!.Value, 30, 32);
    }

    [Fact]
    public void Identity_resolved_sender_takes_the_lock_and_keeps_it()
    {
        var senderLock = new AdvertisementSenderLock();
        senderLock.Offer(Status(Neighbour, 70), -45, At(0));
        Assert.True(senderLock.Offer(Status(Own, 80, resolved: true), -75, At(0.5)));
        Assert.Equal(Own, senderLock.LockedAddress);

        for (var second = 1; second <= 30; second++)
        {
            Assert.False(senderLock.Offer(Status(Neighbour, 70), -40, At(second)));
            Assert.True(senderLock.Offer(Status(Own, 80, resolved: true), -75, At(second + 0.5)));
        }
    }

    [Fact]
    public void Reset_forgets_every_sender()
    {
        var senderLock = new AdvertisementSenderLock(acquireWindow: TimeSpan.Zero, minimumSightings: 1);
        Assert.True(senderLock.Offer(Status(Own, 80), -50, At(0)));
        senderLock.Offer(Status(Neighbour, 70), -60, At(1));
        Assert.Equal(1, senderLock.IgnoredSenderCount);

        senderLock.Reset();

        Assert.Null(senderLock.LockedAddress);
        Assert.Equal(0, senderLock.IgnoredSenderCount);
        Assert.True(senderLock.Offer(Status(Neighbour, 70), -60, At(2)));
        Assert.Equal(Neighbour, senderLock.LockedAddress);
    }

    [Fact]
    public void Rejects_invalid_settings()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AdvertisementSenderLock(acquireWindow: TimeSpan.FromSeconds(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AdvertisementSenderLock(silenceTimeout: TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AdvertisementSenderLock(switchMarginDb: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AdvertisementSenderLock(switchMarginDb: double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AdvertisementSenderLock(switchHold: TimeSpan.FromSeconds(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AdvertisementSenderLock(minimumSightings: 0));
    }

    [Fact]
    public void Senders_that_change_address_every_message_never_take_the_lock()
    {
        // Some nearby devices send each message from a new address (seen 2026-12-06).
        var senderLock = new AdvertisementSenderLock();
        for (var index = 0; index < 40; index++)
        {
            Assert.False(senderLock.Offer(Status(Transient(index), 50), -35, At(index * 0.5)));
        }

        Assert.Null(senderLock.LockedAddress);
        Assert.Equal(0, senderLock.IgnoredSenderCount);

        // The user's pair, heard about once a second, still takes the lock within 3 messages.
        var firstShownAt = (int?)null;
        for (var second = 20; second <= 25; second++)
        {
            if (senderLock.Offer(Status(Own, 80), -55, At(second)) && firstShownAt is null)
            {
                firstShownAt = second;
            }

            Assert.False(senderLock.Offer(Status(Transient(100 + second), 50), -35, At(second + 0.5)));
        }

        Assert.Equal(22, firstShownAt);
        Assert.Equal(Own, senderLock.LockedAddress);
    }

    private static string Transient(int index) =>
        "02:00:00:00:" + (index / 256).ToString("X2", System.Globalization.CultureInfo.InvariantCulture) + ":" +
        (index % 256).ToString("X2", System.Globalization.CultureInfo.InvariantCulture);

    private static DateTimeOffset At(double seconds) => Start.AddSeconds(seconds);

    private static AirPodsAdvertisementStatus Status(string address, int level, bool resolved = false) => new(
        address,
        Start,
        resolved,
        Paired: true,
        Model: "AirPods Pro 3",
        LeftBattery: level,
        RightBattery: level,
        CaseBattery: null,
        IsLeftInEar: true,
        IsRightInEar: true,
        IsLeftCharging: false,
        IsRightCharging: false,
        IsCaseCharging: false,
        LidOpen: false,
        Color: "Unknown",
        ConnectionState: "Unknown",
        ModelId: AirPodsAdvertisementParser.AirPodsPro3ModelId);
}
