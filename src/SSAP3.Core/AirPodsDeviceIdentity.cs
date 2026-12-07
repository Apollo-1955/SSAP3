namespace SSAP3.Core;

/// <summary>
/// Decides whether a paired classic Bluetooth device is a pair of AirPods.
/// <para>
/// The device name is not enough: users rename their AirPods, and a renamed pair
/// was reported as "Not paired" (2026-12-06), which also left the advertisement
/// model filter without a model. Windows records the Bluetooth Device ID
/// (Apple vendor <c>0x004C</c> plus a product ID, e.g. <c>0x2027</c> for AirPods
/// Pro 3) for every paired Apple device, and that survives a rename.
/// </para>
/// </summary>
public static class AirPodsDeviceIdentity
{
    /// <summary>
    /// True when Windows recorded an Apple product ID that belongs to a known AirPods
    /// model, or, failing that, when the device name contains "AirPods".
    /// </summary>
    /// <param name="name">The device name Windows reports, which the user may have changed.</param>
    /// <param name="appleProductId">The Apple (vendor 0x004C) Device ID product ID, or null when none was recorded.</param>
    public static bool IsAirPods(string? name, int? appleProductId) =>
        (appleProductId is { } productId && AirPodsAdvertisementParser.IsKnownAirPodsProductId(productId)) ||
        (name?.Contains("AirPods", StringComparison.OrdinalIgnoreCase) ?? false);
}
