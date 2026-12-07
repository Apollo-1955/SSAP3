using System.Runtime.InteropServices;
using SSAP3.Core;

namespace SSAP3.Platform.Windows;

public static class WindowsRememberedAirPodsFinder
{
    /// <summary>
    /// Finds the paired AirPods, preferring a connected pair. A device counts as AirPods
    /// when Windows recorded a known AirPods product ID for it (so renamed AirPods are
    /// found) or its name contains "AirPods" (<see cref="AirPodsDeviceIdentity"/>).
    /// </summary>
    public static RememberedBluetoothDevice? FindBest()
    {
        var candidates = new List<RememberedBluetoothDevice>();
        var appleProductIds = WindowsBluetoothIdentity.GetAppleProductIds();
        var radioParameters = new BluetoothFindRadioParameters
        {
            Size = Marshal.SizeOf<BluetoothFindRadioParameters>(),
        };

        var radioSearch = BluetoothFindFirstRadio(ref radioParameters, out var radio);
        if (radioSearch == 0)
        {
            return null;
        }

        try
        {
            do
            {
                try
                {
                    candidates.AddRange(FindOnRadio(radio, appleProductIds));
                }
                finally
                {
                    _ = CloseHandle(radio);
                }
            }
            while (BluetoothFindNextRadio(radioSearch, out radio));
        }
        finally
        {
            _ = BluetoothFindRadioClose(radioSearch);
        }

        return candidates
            .OrderByDescending(device => device.Connected)
            .ThenByDescending(device => device.AppleProductId is not null)
            .ThenByDescending(device => device.Authenticated)
            .FirstOrDefault();
    }

    /// <summary>The Apple product ID Windows recorded for a device, or null.</summary>
    internal static int? ProductIdFor(ulong address, IReadOnlyDictionary<string, int> appleProductIds) =>
        appleProductIds.TryGetValue(address.ToString("X12", System.Globalization.CultureInfo.InvariantCulture), out var productId)
            ? productId
            : null;

    private static IEnumerable<RememberedBluetoothDevice> FindOnRadio(
        nint radio,
        IReadOnlyDictionary<string, int> appleProductIds)
    {
        var parameters = new BluetoothDeviceSearchParameters
        {
            Size = Marshal.SizeOf<BluetoothDeviceSearchParameters>(),
            ReturnAuthenticated = true,
            ReturnRemembered = true,
            ReturnUnknown = false,
            ReturnConnected = true,
            IssueInquiry = false,
            TimeoutMultiplier = 2,
            RadioHandle = radio,
        };
        var native = NewDeviceInfo();
        var search = BluetoothFindFirstDevice(ref parameters, ref native);
        if (search == 0)
        {
            yield break;
        }

        try
        {
            do
            {
                var productId = ProductIdFor(native.Address, appleProductIds);
                if (AirPodsDeviceIdentity.IsAirPods(native.Name, productId))
                {
                    yield return new RememberedBluetoothDevice(
                        native.Name,
                        FormatAddress(native.Address),
                        native.Connected,
                        native.Authenticated,
                        productId is { } known && AirPodsAdvertisementParser.IsKnownAirPodsProductId(known) ? known : null);
                }

                native = NewDeviceInfo();
            }
            while (BluetoothFindNextDevice(search, ref native));
        }
        finally
        {
            _ = BluetoothFindDeviceClose(search);
        }
    }

    private static BluetoothDeviceInfo NewDeviceInfo() =>
        new() { Size = Marshal.SizeOf<BluetoothDeviceInfo>() };

    private static string FormatAddress(ulong address)
    {
        var value = address.ToString("X12");
        return string.Join(
            ':',
            Enumerable.Range(0, 6).Select(index => value.Substring(index * 2, 2)));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BluetoothFindRadioParameters
    {
        public int Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BluetoothDeviceSearchParameters
    {
        public int Size;

        [MarshalAs(UnmanagedType.Bool)]
        public bool ReturnAuthenticated;

        [MarshalAs(UnmanagedType.Bool)]
        public bool ReturnRemembered;

        [MarshalAs(UnmanagedType.Bool)]
        public bool ReturnUnknown;

        [MarshalAs(UnmanagedType.Bool)]
        public bool ReturnConnected;

        [MarshalAs(UnmanagedType.Bool)]
        public bool IssueInquiry;

        public byte TimeoutMultiplier;
        public nint RadioHandle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BluetoothDeviceInfo
    {
        public int Size;
        public ulong Address;
        public uint ClassOfDevice;

        [MarshalAs(UnmanagedType.Bool)]
        public bool Connected;

        [MarshalAs(UnmanagedType.Bool)]
        public bool Remembered;

        [MarshalAs(UnmanagedType.Bool)]
        public bool Authenticated;

        private SystemTime lastSeen;
        private SystemTime lastUsed;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
        public string Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        private ushort year;
        private ushort month;
        private ushort dayOfWeek;
        private ushort day;
        private ushort hour;
        private ushort minute;
        private ushort second;
        private ushort milliseconds;
    }

    [DllImport("BluetoothApis.dll", SetLastError = true)]
    private static extern nint BluetoothFindFirstRadio(
        ref BluetoothFindRadioParameters parameters,
        out nint radio);

    [DllImport("BluetoothApis.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindNextRadio(nint search, out nint radio);

    [DllImport("BluetoothApis.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindRadioClose(nint search);

    [DllImport("BluetoothApis.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint BluetoothFindFirstDevice(
        ref BluetoothDeviceSearchParameters parameters,
        ref BluetoothDeviceInfo device);

    [DllImport("BluetoothApis.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindNextDevice(
        nint search,
        ref BluetoothDeviceInfo device);

    [DllImport("BluetoothApis.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindDeviceClose(nint search);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}

/// <param name="AppleProductId">The known AirPods product ID Windows recorded (e.g. 0x2027), or null when the pair was found by name only.</param>
public sealed record RememberedBluetoothDevice(
    string Name,
    string Address,
    bool Connected,
    bool Authenticated,
    int? AppleProductId = null);
