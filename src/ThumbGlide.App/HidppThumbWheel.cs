using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using ThumbGlide.App.Interop;

namespace ThumbGlide.App;

/// <summary>
/// A Logitech HID++ 2.0 link to the thumb-wheel feature (0x2150). Options+
/// keeps this wheel in <em>diverted</em> reporting, which hides it from Windows
/// and lets the vendor software decide per application whether to emit
/// horizontal scroll. Native reporting makes the mouse emit ordinary
/// <c>WM_MOUSEHWHEEL</c> events, which the wheel hook can then see and fold.
/// </summary>
/// <remarks>
/// HID++ replies arrive as input reports on the same collection, so requests
/// need a reader thread. Notifications (keep-alives, diverted wheel events)
/// carry software id 0 and are discarded.
/// </remarks>
internal sealed class HidppThumbWheel : IDisposable
{
    private const byte ShortReportId = 0x10;
    private const byte LongReportId = 0x11;
    private const ushort RootFeatureId = 0x0000;
    private const ushort ThumbWheelFeatureId = 0x2150;
    private const byte DirectDeviceIndex = 0xFF;
    private const int DiscoveryTimeoutMs = 150;
    private const int RequestTimeoutMs = 750;

    /// <summary>
    /// Direct (Bluetooth/USB cable) devices answer on 0xFF. Receivers keep the
    /// paired device in a slot from 1 to 6, and bolt/Unifying receivers expose
    /// the same vendor collection for all of them, so both are probed.
    /// </summary>
    private static readonly byte[] ProbeIndices = [DirectDeviceIndex, 1, 2, 3, 4, 5, 6];

    private readonly IntPtr _handle;
    private readonly int _reportLength;
    private readonly byte _reportId;
    private readonly BlockingCollection<byte[]> _incoming = new();
    private readonly Thread _reader;
    private readonly object _requestGate = new();
    private int _sequence;
    private volatile bool _stopped;
    private volatile bool _faulted;
    private bool _disposed;

    private HidppThumbWheel(IntPtr handle, string description, int reportLength)
    {
        _handle = handle;
        Description = description;
        _reportLength = reportLength;
        _reportId = reportLength >= 20 ? LongReportId : ShortReportId;
        _reader = new Thread(ReadLoop)
        {
            IsBackground = true,
            Name = "HID++ thumb wheel",
        };
        _reader.Start();
    }

    /// <summary>Product string, or the vendor/product ids when it is empty.</summary>
    public string Description { get; }

    /// <summary>Feature index of 0x2150 on this device, discovered once.</summary>
    public byte FeatureIndex { get; private set; }

    private byte DeviceIndex { get; set; } = DirectDeviceIndex;

    /// <summary>
    /// Finds the first HID++ collection whose device exposes the thumb-wheel
    /// feature. Read-only failure modes return null: the caller treats that as
    /// "no thumb wheel to manage" and never blocks the wheel hook on it.
    /// </summary>
    public static HidppThumbWheel? Open()
    {
        // Materialise the list so the enumeration's read-only handles are
        // closed before any read-write handle is opened.
        foreach (var candidate in EnumerateCollections().ToList())
        {
            var handle = HidMethods.CreateFile(
                candidate.Path,
                HidMethods.GenericRead | HidMethods.GenericWrite,
                HidMethods.ShareReadWrite,
                IntPtr.Zero,
                HidMethods.OpenExisting,
                0,
                IntPtr.Zero);

            if (handle == IntPtr.Zero || handle == HidMethods.InvalidHandleValue)
            {
                continue;
            }

            var connection = new HidppThumbWheel(handle, candidate.Description, candidate.ReportLength);
            try
            {
                foreach (var index in ProbeIndices)
                {
                    connection.DeviceIndex = index;
                    var feature = connection.FindFeature(ThumbWheelFeatureId);
                    if (feature is not null)
                    {
                        connection.FeatureIndex = feature.Value;
                        return connection;
                    }
                }
            }
            catch (Exception)
            {
                // A malformed reply must only disqualify this collection.
            }

            connection.Dispose();
        }

        return null;
    }

    /// <summary>
    /// Read-only description of the thumb wheel for diagnostics. Never changes
    /// the device; null when no HID++ thumb wheel is present.
    /// </summary>
    public static string Describe()
    {
        using var device = Open();
        if (device is null)
        {
            return "no Logitech HID++ thumb wheel found";
        }

        if (!device.TryGetReporting(out var diverted, out var inverted))
        {
            return $"unreadable ({device.Description})";
        }

        return $"{(diverted ? "diverted" : "native")}{(inverted ? ", inverted" : string.Empty)} ({device.Description})";
    }

    /// <summary>Reads the current reporting mode and direction flag.</summary>
    public bool TryGetReporting(out bool diverted, out bool inverted)
    {
        diverted = false;
        inverted = false;

        var reply = Request(FeatureIndex, 1, ReadOnlySpan<byte>.Empty);
        if (reply is null || reply.Length < 6)
        {
            return false;
        }

        diverted = reply[4] == 1;
        inverted = (reply[5] & 0x01) != 0;
        return true;
    }

    /// <summary>
    /// Switches the wheel to native reporting while preserving its direction
    /// so folding behaves exactly as it did while Options+ was in the path.
    /// </summary>
    public bool TrySetNative(bool inverted)
    {
        Span<byte> parameters = stackalloc byte[3];
        parameters[0] = 0;
        parameters[1] = inverted ? (byte)1 : (byte)0;
        parameters[2] = 0;
        return Request(FeatureIndex, 2, parameters) is not null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stopped = true;
        HidMethods.CancelIoEx(_handle, IntPtr.Zero);
        TryComplete();
        _reader.Join(500);
        HidMethods.CloseHandle(_handle);
        _incoming.Dispose();
    }

    private byte? FindFeature(ushort featureId)
    {
        Span<byte> parameters = stackalloc byte[2];
        parameters[0] = (byte)(featureId >> 8);
        parameters[1] = (byte)featureId;

        var reply = Request((byte)RootFeatureId, 0, parameters, DiscoveryTimeoutMs);
        return reply is null || reply.Length <= 4 || reply[4] == 0 ? null : reply[4];
    }

    private byte[]? Request(byte feature, byte function, ReadOnlySpan<byte> parameters, int timeoutMs = RequestTimeoutMs)
    {
        lock (_requestGate)
        {
            if (_faulted || _stopped)
            {
                return null;
            }

            // Drop replies and notifications left over from earlier requests.
            while (_incoming.TryTake(out _, 0))
            {
            }

            var softwareId = (byte)((_sequence++ % 14) + 1);
            var message = new byte[_reportLength];
            message[0] = _reportId;
            message[1] = DeviceIndex;
            message[2] = feature;
            message[3] = (byte)((function << 4) | softwareId);
            parameters[..Math.Min(parameters.Length, _reportLength - 4)].CopyTo(message.AsSpan(4));

            if (!HidMethods.WriteFile(_handle, message, message.Length, out var written, IntPtr.Zero) ||
                written != message.Length)
            {
                _faulted = true;
                return null;
            }

            var deadline = Environment.TickCount64 + timeoutMs;
            while (true)
            {
                var remaining = (int)(deadline - Environment.TickCount64);
                if (remaining <= 0)
                {
                    return null;
                }

                byte[]? report;
                try
                {
                    if (!_incoming.TryTake(out report, remaining))
                    {
                        return null;
                    }
                }
                catch (ObjectDisposedException)
                {
                    return null;
                }

                if (report is null || report.Length < 4)
                {
                    continue;
                }

                // Software id 0 marks a notification rather than a reply.
                if ((report[3] & 0x0F) != softwareId)
                {
                    continue;
                }

                // Feature 0xFF is HID++'s error reply.
                if (report[2] == 0xFF)
                {
                    return null;
                }

                return report;
            }
        }
    }

    private void ReadLoop()
    {
        var buffer = new byte[_reportLength];
        while (!_stopped)
        {
            if (!HidMethods.ReadFile(_handle, buffer, buffer.Length, out var read, IntPtr.Zero) || read <= 0)
            {
                _faulted = true;
                TryComplete();
                return;
            }

            var report = new byte[read];
            Buffer.BlockCopy(buffer, 0, report, 0, read);

            try
            {
                _incoming.Add(report);
            }
            catch (InvalidOperationException)
            {
                // CompleteAdding ran while we were reading: shutting down.
                return;
            }
        }
    }

    private void TryComplete()
    {
        try
        {
            _incoming.CompleteAdding();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static IEnumerable<Candidate> EnumerateCollections()
    {
        HidMethods.HidD_GetHidGuid(out var hidGuid);
        var set = HidMethods.SetupDiGetClassDevs(
            ref hidGuid,
            IntPtr.Zero,
            IntPtr.Zero,
            HidMethods.DigcfPresent | HidMethods.DigcfDeviceInterface);

        if (set == IntPtr.Zero || set == HidMethods.InvalidHandleValue)
        {
            yield break;
        }

        try
        {
            // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA. The struct is 6 bytes
            // on 32-bit (DWORD + WCHAR) and padded to 8 on 64-bit.
            var detailSize = IntPtr.Size == 8 ? 8 : 4 + Marshal.SystemDefaultCharSize;

            for (var index = 0u; ; ++index)
            {
                var data = new HidMethods.DeviceInterfaceData
                {
                    Size = (uint)Marshal.SizeOf<HidMethods.DeviceInterfaceData>(),
                };

                if (!HidMethods.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, index, ref data))
                {
                    yield break;
                }

                var detail = Marshal.AllocHGlobal(2048);
                try
                {
                    Marshal.WriteInt32(detail, 0, detailSize);
                    if (!HidMethods.SetupDiGetDeviceInterfaceDetail(
                            set, ref data, detail, 2048, out _, IntPtr.Zero))
                    {
                        continue;
                    }

                    var path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                    if (string.IsNullOrEmpty(path))
                    {
                        continue;
                    }

                    var handle = HidMethods.CreateFile(
                        path,
                        HidMethods.GenericRead,
                        HidMethods.ShareReadWrite,
                        IntPtr.Zero,
                        HidMethods.OpenExisting,
                        0,
                        IntPtr.Zero);

                    if (handle == IntPtr.Zero || handle == HidMethods.InvalidHandleValue)
                    {
                        continue;
                    }

                    try
                    {
                        var attributes = new HidMethods.HidAttributes
                        {
                            Size = (uint)Marshal.SizeOf<HidMethods.HidAttributes>(),
                        };

                        if (!HidMethods.HidD_GetAttributes(handle, ref attributes))
                        {
                            continue;
                        }

                        if (!HidMethods.HidD_GetPreparsedData(handle, out var preparsed))
                        {
                            continue;
                        }

                        var caps = new HidMethods.HidpCaps();
                        try
                        {
                            // HIDP_STATUS_SUCCESS
                            if (HidMethods.HidP_GetCaps(preparsed, ref caps) != 0x00110000)
                            {
                                continue;
                            }
                        }
                        finally
                        {
                            HidMethods.HidD_FreePreparsedData(preparsed);
                        }

                        // A thumb wheel shares the vendor collection. Short
                        // HID++ reports (7 bytes) are enough for 0x2150, so
                        // anything at least that large qualifies.
                        if (caps.UsagePage != HidMethods.VendorDefinedUsagePage ||
                            caps.InputReportByteLength < 7)
                        {
                            continue;
                        }

                        var product = new StringBuilder(256);
                        HidMethods.HidD_GetProductString(handle, product, product.Capacity * 2);
                        var description = product.Length > 0
                            ? product.ToString()
                            : $"{attributes.VendorId:X4}:{attributes.ProductId:X4}";

                        yield return new Candidate(path, description, caps.InputReportByteLength);
                    }
                    finally
                    {
                        HidMethods.CloseHandle(handle);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detail);
                }
            }
        }
        finally
        {
            HidMethods.SetupDiDestroyDeviceInfoList(set);
        }
    }

    private readonly record struct Candidate(string Path, string Description, int ReportLength);
}
