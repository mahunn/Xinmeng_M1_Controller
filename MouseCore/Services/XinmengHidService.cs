using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace MouseCore.Services;

public enum XinmengTransportKind
{
    Unknown,
    Bluetooth,
    UsbWired,
    Dongle24G
}

public sealed class XinmengHardwareStatus
{
    public bool Connected { get; init; }
    public XinmengTransportKind Transport { get; init; }
    public string TransportLabel => Transport switch
    {
        XinmengTransportKind.Bluetooth => "Bluetooth",
        XinmengTransportKind.UsbWired => "USB Cable",
        XinmengTransportKind.Dongle24G => "2.4 GHz Dongle",
        _ => "Not Detected"
    };
    public uint DeviceId { get; init; }
    public string FirmwareVersion { get; init; } = "";
    public int? BatteryPercent { get; init; }
    public int Sleep24gSeconds { get; init; }
    public int SleepBtSeconds { get; init; }
    public int ActiveSleepSeconds => Transport == XinmengTransportKind.Bluetooth ? SleepBtSeconds : Sleep24gSeconds;
    public int DebounceMs { get; init; }
    public int? PollingRateHz { get; init; }
    public string Message { get; init; } = "";
}

/// <summary>
/// Communicates directly with the Xinmeng M1 (VID 0x3151, RY6601 protocol) over
/// Bluetooth (0xFF55:0x0202 report 6), USB cable (0xFFFF:0x0002 feature), or
/// 2.4 GHz dongle relay (0xF6/0xF7/0xFC) to read status and configure onboard sleep timers.
/// </summary>
public sealed class XinmengHidService : IDisposable
{
    private const ushort VendorIdXinmeng = 0x3151;
    private const ushort PidBt = 0x503C;
    private const ushort PidUsb = 0x5043;
    private const ushort PidDongle = 0x5045;
    private const ushort PidDongleAlt = 0x5007;

    private const ushort UsagePageBt = 0xFF55;
    private const ushort UsageBt = 0x0202;
    private const ushort UsagePageUsb = 0xFFFF;
    private const ushort UsageUsb = 0x0002;

    private const byte BtReportId = 0x06;
    private const byte BtEnvelope = 0x55;
    private const byte BtWriteAck = 0x66;
    private const byte BtBatteryCmd = 0x77;
    private const byte BtSleepingTag = 0x88;

    private const byte CmdGetUsbVersion = 0x8F;
    private const byte CmdGetAllParams = 0x9F;
    private const byte CmdSetSleep24g = 0x06;
    private const byte CmdSetSleepBt = 0x07;

    private const byte DongleSelectTarget = 0xF6;
    private const byte DongleGetStatus = 0xF7;
    private const byte DongleNoticeRead = 0xFC;
    private const byte TargetMouse = 0x05;

    private static readonly uint[] VerifiedDeviceIds = { 3698u, 3854u }; // M1 (0x0E72), M3 (0x0F0E)

    private readonly SemaphoreSlim _ioLock = new(1, 1);

    private sealed record HidEndpoint(string DevicePath, ushort ProductId, XinmengTransportKind Transport);

    public async Task<XinmengHardwareStatus> ReadStatusAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => ReadStatusCore(ct), ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<XinmengHardwareStatus> SetSleepTimeoutAsync(int seconds, CancellationToken ct = default)
    {
        int clamped = Math.Clamp(seconds, 0, 65535);
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => SetSleepTimeoutCore(clamped, ct), ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private XinmengHardwareStatus ReadStatusCore(CancellationToken ct)
    {
        var endpoints = FindEndpoints();
        if (endpoints.Count == 0)
        {
            return new XinmengHardwareStatus
            {
                Connected = false,
                Message = "Xinmeng M1 HID interface not found. Make sure the mouse is connected and awake."
            };
        }

        string lastError = "Unable to communicate with mouse.";
        foreach (var ep in endpoints)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return ReadEndpointStatus(ep);
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
            }
        }

        return new XinmengHardwareStatus
        {
            Connected = false,
            Message = lastError
        };
    }

    private XinmengHardwareStatus SetSleepTimeoutCore(int seconds, CancellationToken ct)
    {
        var endpoints = FindEndpoints();
        if (endpoints.Count == 0)
            throw new InvalidOperationException("Xinmeng M1 is not connected. Move or click the mouse to wake it, then try again.");

        Exception? lastEx = null;
        foreach (var ep in endpoints)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return WriteSleepAndVerify(ep, seconds);
            }
            catch (Exception ex)
            {
                lastEx = ex;
            }
        }

        throw lastEx ?? new InvalidOperationException("Failed to write sleep timeout to mouse.");
    }

    private XinmengHardwareStatus ReadEndpointStatus(HidEndpoint ep)
    {
        using var handle = OpenEndpoint(ep);
        if (ep.Transport == XinmengTransportKind.Bluetooth)
        {
            using var fs = new FileStream(handle, FileAccess.ReadWrite, 66, isAsync: true);
            int? battery = TryReadBtBattery(fs);
            var (devId, ver) = ReadIdentityBt(fs);
            var parms = ReadAllParamsBt(fs);
            return BuildStatus(ep, devId, ver, battery, parms, "Connected");
        }
        else
        {
            if (ep.Transport == XinmengTransportKind.Dongle24G)
            {
                var dStatus = PollDongleStatus(handle);
                if (!dStatus.mouseOnline)
                    throw new InvalidOperationException("2.4 GHz dongle is plugged in, but mouse is asleep or off. Move the mouse and retry.");

                try
                {
                    var (devId, ver) = ReadIdentityDongle(handle);
                    var parms = ReadAllParamsDongle(handle);
                    int? bat = dStatus.mouseBattery is > 0 and <= 100 ? dStatus.mouseBattery : null;
                    return BuildStatus(ep, devId, ver, bat, parms, "Connected");
                }
                finally
                {
                    TryReleaseDongleRelay(handle);
                }
            }
            else
            {
                var (devId, ver) = ReadIdentityDirect(handle);
                var parms = ReadAllParamsDirect(handle);
                return BuildStatus(ep, devId, ver, null, parms, "Connected");
            }
        }
    }

    private XinmengHardwareStatus WriteSleepAndVerify(HidEndpoint ep, int seconds)
    {
        byte lo = (byte)(seconds & 0xFF);
        byte hi = (byte)((seconds >> 8) & 0xFF);
        byte[] cmd24g = BuildRy6601Command(CmdSetSleep24g, lo, hi);
        byte[] cmdBt = BuildRy6601Command(CmdSetSleepBt, lo, hi);

        using var handle = OpenEndpoint(ep);
        if (ep.Transport == XinmengTransportKind.Bluetooth)
        {
            using var fs = new FileStream(handle, FileAccess.ReadWrite, 66, isAsync: true);
            var (devId, ver) = ReadIdentityBt(fs);
            EnsureVerifiedDevice(devId);

            WriteBtCommand(fs, cmd24g);
            WriteBtCommand(fs, cmdBt);

            var parms = ReadAllParamsBt(fs);
            if (parms.sleep24g != seconds || parms.sleepBt != seconds)
                throw new InvalidOperationException($"Mouse did not keep {seconds}s (read back 2.4G={parms.sleep24g}s, BT={parms.sleepBt}s).");

            int? battery = TryReadBtBattery(fs);
            return BuildStatus(ep, devId, ver, battery, parms, $"Saved to mouse flash ({FormatDuration(seconds)})");
        }
        else if (ep.Transport == XinmengTransportKind.Dongle24G)
        {
            var dStatus = PollDongleStatus(handle);
            if (!dStatus.mouseOnline)
                throw new InvalidOperationException("Mouse is asleep or offline. Move the mouse first, then click Apply.");

            try
            {
                var (devId, ver) = ReadIdentityDongle(handle);
                EnsureVerifiedDevice(devId);

                WriteDongleCommand(handle, cmd24g);
                WriteDongleCommand(handle, cmdBt);

                var parms = ReadAllParamsDongle(handle);
                if (parms.sleep24g != seconds || parms.sleepBt != seconds)
                    throw new InvalidOperationException($"Mouse did not keep {seconds}s (read back 2.4G={parms.sleep24g}s, BT={parms.sleepBt}s).");

                int? bat = dStatus.mouseBattery is > 0 and <= 100 ? dStatus.mouseBattery : null;
                return BuildStatus(ep, devId, ver, bat, parms, $"Saved to mouse flash ({FormatDuration(seconds)})");
            }
            finally
            {
                TryReleaseDongleRelay(handle);
            }
        }
        else
        {
            var (devId, ver) = ReadIdentityDirect(handle);
            EnsureVerifiedDevice(devId);

            SendDirectFeature(handle, cmd24g);
            Thread.Sleep(60);
            SendDirectFeature(handle, cmdBt);
            Thread.Sleep(60);

            var parms = ReadAllParamsDirect(handle);
            if (parms.sleep24g != seconds || parms.sleepBt != seconds)
                throw new InvalidOperationException($"Mouse did not keep {seconds}s (read back 2.4G={parms.sleep24g}s, BT={parms.sleepBt}s).");

            return BuildStatus(ep, devId, ver, null, parms, $"Saved to mouse flash ({FormatDuration(seconds)})");
        }
    }

    private static void EnsureVerifiedDevice(uint devId)
    {
        foreach (uint id in VerifiedDeviceIds)
        {
            if (devId == id)
                return;
        }
        throw new InvalidOperationException($"Unrecognized RY6601 device ID {devId}; write aborted for safety.");
    }

    private static XinmengHardwareStatus BuildStatus(
        HidEndpoint ep,
        uint devId,
        ushort ver,
        int? battery,
        (int sleep24g, int sleepBt, int debounce, int? rateHz) parms,
        string msg)
    {
        return new XinmengHardwareStatus
        {
            Connected = true,
            Transport = ep.Transport,
            DeviceId = devId,
            FirmwareVersion = ver > 0 ? $"v{(ver >> 8) & 0xFF}.{ver & 0xFF:D2}" : "",
            BatteryPercent = battery,
            Sleep24gSeconds = parms.sleep24g,
            SleepBtSeconds = parms.sleepBt,
            DebounceMs = parms.debounce,
            PollingRateHz = parms.rateHz,
            Message = msg
        };
    }

    public static string FormatDuration(int seconds)
    {
        if (seconds <= 0)
            return "Never";
        if (seconds < 60)
            return $"{seconds} sec";
        if (seconds % 60 == 0)
        {
            int mins = seconds / 60;
            return mins == 1 ? "1 min" : $"{mins} min";
        }
        return $"{seconds / 60}m {seconds % 60}s";
    }

    // -------------------------------------------------------------------------
    // Packet helpers
    // -------------------------------------------------------------------------

    private static byte[] BuildRy6601Command(params byte[] cmd)
    {
        byte[] buf = new byte[64];
        Array.Copy(cmd, buf, Math.Min(cmd.Length, 64));
        int sum = 0;
        for (int i = 0; i < 7; i++)
            sum = (sum + buf[i]) & 0xFF;
        buf[7] = (byte)((255 - sum) & 0xFF);
        return buf;
    }

    private static (uint deviceId, ushort version) ParseIdentity(byte[] reply64)
    {
        if (reply64[0] != CmdGetUsbVersion)
            throw new InvalidOperationException("Unexpected identity reply.");
        uint devId = (uint)(reply64[1] | (reply64[2] << 8) | (reply64[3] << 16) | (reply64[4] << 24));
        ushort ver = (ushort)(reply64[5] | (reply64[6] << 8));
        return (devId, ver);
    }

    private static (int sleep24g, int sleepBt, int debounce, int? rateHz) ParseAllParams(byte[] reply64)
    {
        if (reply64[0] != CmdGetAllParams)
            throw new InvalidOperationException("Unexpected params reply.");

        int debounce = reply64[9];
        int sleep24g = reply64[11] | (reply64[12] << 8);
        int sleepBt = reply64[13] | (reply64[14] << 8);
        int? rateHz = reply64[15] switch
        {
            1 => 1000,
            2 => 500,
            4 => 250,
            8 => 125,
            _ => null
        };
        return (sleep24g, sleepBt, debounce, rateHz);
    }

    // -------------------------------------------------------------------------
    // Bluetooth (Report ID 6, 65-byte payload -> 66-byte Windows HID buffer)
    // -------------------------------------------------------------------------

    private static int? TryReadBtBattery(FileStream fs)
    {
        try
        {
            byte[] req = new byte[66];
            req[0] = BtReportId;
            req[1] = BtBatteryCmd;
            fs.Write(req, 0, 66);
            fs.Flush();

            byte[]? resp = ReadBtMatching(fs, b => b[0] == BtReportId && (b[1] == BtBatteryCmd || b[1] == BtSleepingTag), 1800);
            if (resp != null && resp[1] == BtBatteryCmd && resp[2] <= 100)
                return resp[2];
        }
        catch
        {
        }
        return null;
    }

    private static (uint, ushort) ReadIdentityBt(FileStream fs)
    {
        byte[] reply = ExchangeBt(fs, BuildRy6601Command(CmdGetUsbVersion), CmdGetUsbVersion);
        return ParseIdentity(reply);
    }

    private static (int sleep24g, int sleepBt, int debounce, int? rateHz) ReadAllParamsBt(FileStream fs)
    {
        byte[] reply = ExchangeBt(fs, BuildRy6601Command(CmdGetAllParams), CmdGetAllParams);
        return ParseAllParams(reply);
    }

    private static byte[] ExchangeBt(FileStream fs, byte[] cmd64, byte expectedCmd)
    {
        byte[] pkt = WrapBt(cmd64);
        fs.Write(pkt, 0, 66);
        fs.Flush();

        byte[]? resp = ReadBtMatching(fs, b => b[0] == BtReportId && b[1] == BtEnvelope && b[2] == expectedCmd, 3000);
        if (resp == null)
            throw new TimeoutException("Mouse did not respond over Bluetooth. Move the mouse and try again.");

        byte[] reply64 = new byte[64];
        Array.Copy(resp, 2, reply64, 0, 64);
        return reply64;
    }

    private static void WriteBtCommand(FileStream fs, byte[] cmd64)
    {
        byte[] pkt = WrapBt(cmd64);
        fs.Write(pkt, 0, 66);
        fs.Flush();

        // Wait briefly for optional 0x66 ACK packet
        ReadBtMatching(fs, b => b[0] == BtReportId && b[1] == BtWriteAck, 600);
        Thread.Sleep(35);
    }

    private static byte[] WrapBt(byte[] cmd64)
    {
        byte[] pkt = new byte[66];
        pkt[0] = BtReportId;
        pkt[1] = BtEnvelope;
        Array.Copy(cmd64, 0, pkt, 2, 64);
        return pkt;
    }

    private static byte[]? ReadBtMatching(FileStream fs, Func<byte[], bool> predicate, int timeoutMs)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        byte[] buf = new byte[66];
        while (Environment.TickCount64 < deadline)
        {
            int remaining = (int)Math.Max(50, deadline - Environment.TickCount64);
            using var cts = new CancellationTokenSource(remaining);
            try
            {
                var task = fs.ReadAsync(buf, 0, 66, cts.Token);
                task.GetAwaiter().GetResult();
                if (task.Result == 66 && predicate(buf))
                    return (byte[])buf.Clone();
            }
            catch
            {
                break;
            }
        }
        return null;
    }

    // -------------------------------------------------------------------------
    // USB Direct (64-byte feature report -> 65-byte Windows HID buffer with ID 0)
    // -------------------------------------------------------------------------

    private static (uint, ushort) ReadIdentityDirect(SafeFileHandle handle)
    {
        byte[] reply = ExchangeDirectFeature(handle, BuildRy6601Command(CmdGetUsbVersion), CmdGetUsbVersion);
        return ParseIdentity(reply);
    }

    private static (int sleep24g, int sleepBt, int debounce, int? rateHz) ReadAllParamsDirect(SafeFileHandle handle)
    {
        byte[] reply = ExchangeDirectFeature(handle, BuildRy6601Command(CmdGetAllParams), CmdGetAllParams);
        return ParseAllParams(reply);
    }

    private static byte[] ExchangeDirectFeature(SafeFileHandle handle, byte[] cmd64, byte expectedCmd)
    {
        SendDirectFeature(handle, cmd64);
        Thread.Sleep(25);
        byte[] reply = ReadDirectFeature(handle);
        if (reply[0] != expectedCmd)
            throw new InvalidOperationException($"Unexpected USB reply 0x{reply[0]:X2} for 0x{expectedCmd:X2}.");
        return reply;
    }

    private static void SendDirectFeature(SafeFileHandle handle, byte[] payload64)
    {
        byte[] buf = new byte[65];
        buf[0] = 0x00;
        Array.Copy(payload64, 0, buf, 1, Math.Min(payload64.Length, 64));
        if (!HidD_SetFeature(handle, buf, buf.Length))
            throw new IOException($"HidD_SetFeature failed ({Marshal.GetLastWin32Error()}).");
    }

    private static byte[] ReadDirectFeature(SafeFileHandle handle)
    {
        byte[] buf = new byte[65];
        buf[0] = 0x00;
        if (!HidD_GetFeature(handle, buf, buf.Length))
            throw new IOException($"HidD_GetFeature failed ({Marshal.GetLastWin32Error()}).");
        byte[] reply = new byte[64];
        Array.Copy(buf, 1, reply, 0, 64);
        return reply;
    }

    // -------------------------------------------------------------------------
    // 2.4 GHz Dongle Relay
    // -------------------------------------------------------------------------

    private static (bool canRead, bool canSend, bool mouseOnline, byte mouseBattery) PollDongleStatus(SafeFileHandle handle)
    {
        SendDirectFeature(handle, new byte[] { DongleGetStatus });
        Thread.Sleep(15);
        byte[] r = ReadDirectFeature(handle);
        return (r[0] == 1, r[5] == 1, r[4] == 0, r[2]);
    }

    private static void SelectMouseTarget(SafeFileHandle handle)
    {
        SendDirectFeature(handle, new byte[] { DongleSelectTarget, TargetMouse });
        Thread.Sleep(50);
    }

    private static void TryReleaseDongleRelay(SafeFileHandle handle)
    {
        try
        {
            SendDirectFeature(handle, new byte[] { DongleSelectTarget, 0x00 });
            Thread.Sleep(20);
        }
        catch
        {
        }
    }

    private static bool WaitDongleReady(SafeFileHandle handle, bool waitSend)
    {
        for (int i = 0; i < 8; i++)
        {
            Thread.Sleep(100);
            var st = PollDongleStatus(handle);
            if (waitSend ? st.canSend : st.canRead)
                return true;
        }
        return false;
    }

    private static (uint, ushort) ReadIdentityDongle(SafeFileHandle handle)
    {
        byte[] reply = ExchangeDongleCommand(handle, BuildRy6601Command(CmdGetUsbVersion), CmdGetUsbVersion);
        return ParseIdentity(reply);
    }

    private static (int sleep24g, int sleepBt, int debounce, int? rateHz) ReadAllParamsDongle(SafeFileHandle handle)
    {
        byte[] reply = ExchangeDongleCommand(handle, BuildRy6601Command(CmdGetAllParams), CmdGetAllParams);
        return ParseAllParams(reply);
    }

    private static byte[] ExchangeDongleCommand(SafeFileHandle handle, byte[] cmd64, byte expectedCmd)
    {
        SelectMouseTarget(handle);
        if (!WaitDongleReady(handle, waitSend: true))
            throw new TimeoutException("2.4 GHz receiver did not become ready to send.");

        SendDirectFeature(handle, cmd64);

        if (!WaitDongleReady(handle, waitSend: false))
            throw new TimeoutException("2.4 GHz receiver did not receive a reply from mouse.");

        SendDirectFeature(handle, new byte[] { DongleNoticeRead });
        Thread.Sleep(15);
        byte[] reply = ReadDirectFeature(handle);
        if (reply[0] != expectedCmd)
            throw new InvalidOperationException($"Unexpected 2.4 GHz reply 0x{reply[0]:X2}.");
        return reply;
    }

    private static void WriteDongleCommand(SafeFileHandle handle, byte[] cmd64)
    {
        SelectMouseTarget(handle);
        if (!WaitDongleReady(handle, waitSend: true))
            throw new TimeoutException("2.4 GHz receiver did not become ready to send.");
        SendDirectFeature(handle, cmd64);
        Thread.Sleep(80);
    }

    // -------------------------------------------------------------------------
    // HID Enumeration
    // -------------------------------------------------------------------------

    private static SafeFileHandle OpenEndpoint(HidEndpoint ep)
    {
        uint flags = ep.Transport == XinmengTransportKind.Bluetooth ? FILE_FLAG_OVERLAPPED : 0u;
        var handle = CreateFile(ep.DevicePath, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, flags, IntPtr.Zero);
        if (handle.IsInvalid)
            throw new IOException($"Cannot open Xinmeng M1 HID endpoint (Err {Marshal.GetLastWin32Error()}).");
        return handle;
    }

    private static List<HidEndpoint> FindEndpoints()
    {
        var results = new List<HidEndpoint>();
        HidD_GetHidGuid(out Guid hidGuid);

        IntPtr devInfo = SetupDiGetClassDevs(ref hidGuid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (devInfo == new IntPtr(-1))
            return results;

        try
        {
            var ifaceData = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            uint index = 0;
            while (SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref hidGuid, index++, ref ifaceData))
            {
                SetupDiGetDeviceInterfaceDetail(devInfo, ref ifaceData, IntPtr.Zero, 0, out int reqSize, IntPtr.Zero);
                if (reqSize <= 0)
                    continue;

                IntPtr detailBuf = Marshal.AllocHGlobal(reqSize);
                try
                {
                    Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(devInfo, ref ifaceData, detailBuf, reqSize, out _, IntPtr.Zero))
                        continue;

                    string? path = Marshal.PtrToStringUni(detailBuf + 4);
                    if (string.IsNullOrWhiteSpace(path))
                        continue;

                    using var probeHandle = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                    if (probeHandle.IsInvalid)
                        continue;

                    var attrs = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                    if (!HidD_GetAttributes(probeHandle, ref attrs) || attrs.VendorID != VendorIdXinmeng)
                        continue;

                    if (!HidD_GetPreparsedData(probeHandle, out IntPtr preparsed))
                        continue;

                    try
                    {
                        HidP_GetCaps(preparsed, out HIDP_CAPS caps);
                        if (caps.UsagePage == UsagePageBt && caps.Usage == UsageBt && (attrs.ProductID == PidBt || caps.InputReportByteLength == 66))
                        {
                            results.Add(new HidEndpoint(path, attrs.ProductID, XinmengTransportKind.Bluetooth));
                        }
                        else if (caps.UsagePage == UsagePageUsb && caps.Usage == UsageUsb && caps.FeatureReportByteLength >= 65)
                        {
                            var transport = (attrs.ProductID == PidDongle || attrs.ProductID == PidDongleAlt)
                                ? XinmengTransportKind.Dongle24G
                                : (attrs.ProductID == PidUsb ? XinmengTransportKind.UsbWired : XinmengTransportKind.Dongle24G);
                            results.Add(new HidEndpoint(path, attrs.ProductID, transport));
                        }
                    }
                    finally
                    {
                        HidD_FreePreparsedData(preparsed);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuf);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfo);
        }

        // Prefer USB wired -> 2.4 GHz Dongle -> Bluetooth
        results.Sort((a, b) => Priority(a.Transport).CompareTo(Priority(b.Transport)));
        return results;
    }

    private static int Priority(XinmengTransportKind kind) => kind switch
    {
        XinmengTransportKind.UsbWired => 0,
        XinmengTransportKind.Dongle24G => 1,
        XinmengTransportKind.Bluetooth => 2,
        _ => 3
    };

    public void Dispose()
    {
        _ioLock.Dispose();
    }

    // -------------------------------------------------------------------------
    // Win32 P/Invokes
    // -------------------------------------------------------------------------

    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    private const uint DIGCF_PRESENT = 0x00000002;
    private const uint DIGCF_DEVICEINTERFACE = 0x00000010;

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetAttributes(SafeFileHandle hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_SetFeature(SafeFileHandle hidDeviceObject, byte[] reportBuffer, int reportBufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetFeature(SafeFileHandle hidDeviceObject, byte[] reportBuffer, int reportBufferLength);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, int deviceInterfaceDetailDataSize, out int requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }
}
