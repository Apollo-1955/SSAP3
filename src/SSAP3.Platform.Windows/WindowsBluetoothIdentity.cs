using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace SSAP3.Platform.Windows;

/// <summary>Reads the Bluetooth Device ID (vendor/product) Windows recorded for a paired device.</summary>
public static partial class WindowsBluetoothIdentity
{
    private const uint CmGetIdListFilterEnumerator = 0x00000001;
    private const uint CrSuccess = 0;

    /// <summary>Finds the Apple product ID (e.g. 0x2027 for AirPods Pro 3) of the paired device at <paramref name="address"/>.</summary>
    public static bool TryGetAppleProductId(string address, out int productId)
    {
        productId = 0;
        var compact = address.Replace(":", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        return compact.Length == 12 && GetAppleProductIds().TryGetValue(compact, out productId);
    }

    /// <summary>
    /// Apple product IDs of every paired Apple device Windows has a Bluetooth service
    /// node for, keyed by the 12-digit upper-case hexadecimal address (no separators).
    /// </summary>
    public static IReadOnlyDictionary<string, int> GetAppleProductIds()
    {
        var productIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var instanceId in EnumerateBthEnumInstanceIds())
        {
            var match = AppleServiceInstance().Match(instanceId);
            if (match.Success &&
                int.TryParse(match.Groups["pid"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var productId))
            {
                productIds.TryAdd(match.Groups["address"].Value.ToUpperInvariant(), productId);
            }
        }

        return productIds;
    }

    private static List<string> EnumerateBthEnumInstanceIds()
    {
        if (CM_Get_Device_ID_List_SizeW(out var length, "BTHENUM", CmGetIdListFilterEnumerator) != CrSuccess ||
            length <= 1 || length > 1 << 22)
        {
            return [];
        }

        var buffer = new char[length];
        return CM_Get_Device_ID_ListW("BTHENUM", buffer, length, CmGetIdListFilterEnumerator) == CrSuccess
            ? [.. new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries)]
            : [];
    }

    [GeneratedRegex(@"_VID&0001004C_PID&(?<pid>[0-9A-F]{4})\\[^\\]*?(?<address>[0-9A-F]{12})_", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AppleServiceInstance();

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint length, uint flags);
}
