using SSAP3.Core;

namespace SSAP3.Core.Tests;

public class AirPodsIdentityTests
{
    [Theory]
    [InlineData("Renamed headphones", 0x2027, true)] // AirPods Pro 3 the user renamed
    [InlineData("Renamed headphones", 0x2024, true)] // AirPods Pro 2 (USB-C)
    [InlineData("AirPods Pro", null, true)] // found by name, as before
    [InlineData("airpods", null, true)]
    [InlineData("Kitchen speaker", null, false)]
    [InlineData("Kitchen speaker", 0x1234, false)] // an Apple product ID that is no known AirPods model
    [InlineData(null, null, false)]
    public void Recognises_airpods_by_product_id_or_name(string? name, int? productId, bool expected) =>
        Assert.Equal(expected, AirPodsDeviceIdentity.IsAirPods(name, productId));

    [Theory]
    [InlineData(0x2027, true)]
    [InlineData(0x2024, true)]
    [InlineData(0x201B, true)]
    [InlineData(0x1234, false)]
    [InlineData(-1, false)]
    [InlineData(0x12027, false)]
    public void Known_airpods_product_ids(int productId, bool expected) =>
        Assert.Equal(expected, AirPodsAdvertisementParser.IsKnownAirPodsProductId(productId));

    [Fact]
    public void Filter_without_a_paired_model_accepts_only_known_airpods_models()
    {
        var parser = new AirPodsAdvertisementParser();
        var filter = new AdvertisementFilter();

        var pro3 = new byte[] { 0x07, 0x19, 0x01, 0x27, 0x20, 0x20, 0x85, 0x19, 0x00, 0x00, 0x05 };
        Assert.True(parser.TryParse("02:00:00:00:00:02", pro3, null, null, out var known));
        Assert.Equal(AdvertisementVerdict.Accepted, filter.Evaluate(known!, -50));

        // A synthetic 19-byte type-0x07 message shaped like those other Apple devices sent
        // in the 2026-12-06 capture. Its "model" bytes are no AirPods model, so its other
        // bytes must not be shown as battery levels.
        var other = new byte[]
        {
            0x07, 0x11, 0x06, 0x5D, 0x17, 0x11, 0x12, 0x13, 0x14, 0x15,
            0x16, 0x17, 0x18, 0x19, 0x1A, 0x1B, 0x1C, 0x1D, 0x1E,
        };
        Assert.True(parser.TryParse("02:00:00:00:00:03", other, null, null, out var unknown));
        Assert.Equal(AdvertisementVerdict.RejectedModel, filter.Evaluate(unknown!, -35));

        filter.PairedModelId = AirPodsAdvertisementParser.AirPodsPro3ModelId;
        Assert.Equal(AdvertisementVerdict.RejectedModel, filter.Evaluate(unknown!, -35));
        Assert.Equal(AdvertisementVerdict.Accepted, filter.Evaluate(known!, -50));
    }
}
