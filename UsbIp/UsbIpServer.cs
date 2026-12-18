using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UsbVirtualizer.Models;

namespace UsbVirtualizer.UsbIp;

public class UsbIpServer
{
    private const ushort UsbIpVersion = 0x0111;
    private const ushort OpReqImport = 0x8003;
    private const ushort OpRepImport = 0x0003;
    private const ushort OpReqDevList = 0x8005;
    private const ushort OpRepDevList = 0x0005;

    private const uint CmdSubmit = 0x00000001;
    private const uint CmdUnlink = 0x00000002;
    private const uint RetSubmit = 0x00000003;
    private const uint RetUnlink = 0x00000004;

    private const int ErrPipe = -32;       // -EPIPE (STALL)
    private const int ErrConnReset = -104; // -ECONNRESET

    private readonly ConcurrentDictionary<string, VirtualUsbDevice> _devices = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, AttachedDeviceSession> _sessions = new(StringComparer.OrdinalIgnoreCase);

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    public bool IsRunning => _listener is not null;
    public int Port { get; private set; } = 3240;

    public event Action<string>? LogMessage;
    public event Action<VirtualUsbDevice, bool>? DeviceAttachmentChanged;
    public event Action<VirtualUsbDevice, byte>? BrightnessChanged;
    public event Action<VirtualUsbDevice>? ResetRequested;
    public event Action<VirtualUsbDevice, int>? ImageReceived;

    public void RegisterDevice(VirtualUsbDevice device)
        => _devices[device.BusId] = device;

    public bool TryRemoveDevice(string busId)
    {
        if (_sessions.ContainsKey(busId))
            return false;
        return _devices.TryRemove(busId, out _);
    }

    public async Task<bool> SendStreamDeckKeyStateAsync(VirtualUsbDevice dev, int keyIndex, bool pressed)
    {
        if (!dev.IsStreamDeck)
            return false;

        StreamDeckPreset preset = dev.StreamDeckPreset!;
        int totalInputs = preset.KeyCount + preset.TouchButtonCount;
        if (keyIndex < 0 || keyIndex >= totalInputs || keyIndex >= dev.KeyStates.Length)
            return false;

        dev.KeyStates[keyIndex] = pressed;

        byte[] report = preset.Protocol == StreamDeckProtocol.V2
            ? UsbDescriptors.BuildV2KeyReport(dev.KeyStates, totalInputs)
            : UsbDescriptors.BuildV1KeyReport(dev.KeyStates, preset.KeyCount);

        return await TrySendInputReportAsync(dev.BusId, report);
    }

    public async Task<bool> SendStreamDeckDialPressAsync(VirtualUsbDevice dev, int dialIndex, bool pressed)
    {
        if (!dev.IsStreamDeck)
            return false;

        StreamDeckPreset preset = dev.StreamDeckPreset!;
        if (preset.Protocol != StreamDeckProtocol.V2 || dialIndex < 0 || dialIndex >= preset.DialCount)
            return false;

        dev.DialStates[dialIndex] = pressed;
        byte[] report = UsbDescriptors.BuildV2DialPressReport(dev.DialStates, preset.DialCount);
        return await TrySendInputReportAsync(dev.BusId, report);
    }

    public async Task<bool> SendStreamDeckDialRotateAsync(VirtualUsbDevice dev, int dialIndex, sbyte delta)
    {
        if (!dev.IsStreamDeck)
            return false;

        StreamDeckPreset preset = dev.StreamDeckPreset!;
        if (preset.Protocol != StreamDeckProtocol.V2 || dialIndex < 0 || dialIndex >= preset.DialCount)
            return false;

        byte[] report = UsbDescriptors.BuildV2DialRotateReport(preset.DialCount, dialIndex, delta);
        return await TrySendInputReportAsync(dev.BusId, report);
    }

    public async Task<bool> TrySendInputReportAsync(string busId, byte[] report)
    {
        if (!_sessions.TryGetValue(busId, out AttachedDeviceSession? session))
            return false;

        if (!session.TryClaimUrbOrBufferReport(report, out uint seqnum, out uint maxLength))
            return true;

        try
        {
            await SendRetSubmitAsync(session, seqnum, 1, maxLength, 0, report, session.Token);
            return true;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException or SocketException)
        {
            return false;
        }
    }

    public void Start(int port)
    {
        if (IsRunning) return;

        Port = port;
        _cts = new CancellationTokenSource();
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();

        Log($"Serveur USB/IP d\u00E9marr\u00E9 sur 127.0.0.1:{port}");
        _ = AcceptLoopAsync(_listener, _cts.Token);
    }

    public void Stop()
    {
        if (!IsRunning) return;

        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }

        _listener = null;
        _cts?.Dispose();
        _cts = null;

        Log("Serveur USB/IP arr\u00EAt\u00E9.");
    }

    private static bool IsHidProfile(UsbDeviceProfile profile)
        => profile is UsbDeviceProfile.HidGeneric or UsbDeviceProfile.StreamDeck;

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                TcpClient client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log($"Erreur accept TCP : {ex.Message}");
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            client.NoDelay = true;
            using NetworkStream stream = client.GetStream();

            byte[] opHeader = new byte[8];
            if (!await ReadExactOrNullAsync(stream, opHeader, ct))
                return;

            ushort version = BinaryPrimitives.ReadUInt16BigEndian(opHeader.AsSpan(0, 2));
            ushort code = BinaryPrimitives.ReadUInt16BigEndian(opHeader.AsSpan(2, 2));

            if (code == OpReqDevList)
                await HandleDevListAsync(stream, ct);
            else if (code == OpReqImport)
                await HandleImportAsync(stream, version, ct);
            else
                Log($"Commande USB/IP inconnue : 0x{code:X4} (version 0x{version:X4})");
        }
    }

    private async Task HandleDevListAsync(NetworkStream stream, CancellationToken ct)
    {
        VirtualUsbDevice[] list = _devices.Values.OrderBy(d => d.DevNum).ToArray();
        byte[] reply = new byte[12 + (list.Length * 316)];

        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(0, 2), UsbIpVersion);
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(2, 2), OpRepDevList);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(4, 4), 0);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(8, 4), (uint)list.Length);

        int offset = 12;
        foreach (VirtualUsbDevice dev in list)
        {
            WriteUsbDeviceStruct(reply.AsSpan(offset, 316), dev, includeInterfaces: true);
            offset += 316;
        }

        await stream.WriteAsync(reply, ct);
        Log($"OP_REQ_DEVLIST -> {list.Length} p\u00E9riph\u00E9rique(s) annonc\u00E9(s).");
    }

    private async Task HandleImportAsync(NetworkStream stream, ushort version, CancellationToken ct)
    {
        byte[] busIdBytes = new byte[32];
        if (!await ReadExactOrNullAsync(stream, busIdBytes, ct))
            return;

        int nullIdx = Array.IndexOf(busIdBytes, (byte)0);
        string busId = Encoding.ASCII.GetString(busIdBytes, 0, nullIdx >= 0 ? nullIdx : busIdBytes.Length).Trim();

        if (!_devices.TryGetValue(busId, out VirtualUsbDevice? dev))
        {
            await SendImportErrorAsync(stream, ct);
            Log($"OP_REQ_IMPORT refus\u00E9 pour '{busId}' (introuvable).");
            return;
        }

        using CancellationTokenSource sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        AttachedDeviceSession session = new(stream, dev, sessionCts.Token);

        if (!_sessions.TryAdd(busId, session))
        {
            await SendImportErrorAsync(stream, ct);
            Log($"OP_REQ_IMPORT refus\u00E9 pour '{busId}' (d\u00E9j\u00E0 attach\u00E9).");
            return;
        }

        try
        {
            byte[] okReply = new byte[8 + 312];
            BinaryPrimitives.WriteUInt16BigEndian(okReply.AsSpan(0, 2), UsbIpVersion);
            BinaryPrimitives.WriteUInt16BigEndian(okReply.AsSpan(2, 2), OpRepImport);
            BinaryPrimitives.WriteUInt32BigEndian(okReply.AsSpan(4, 4), 0);
            WriteUsbDeviceStruct(okReply.AsSpan(8, 312), dev, includeInterfaces: false);
            await stream.WriteAsync(okReply, session.Token);

            dev.CurrentConfiguration = 0;
            Log($"OP_REQ_IMPORT accept\u00E9 : {dev.BusId} [VID:{dev.VidHex} PID:{dev.PidHex}] (client v0x{version:X4})");
            DeviceAttachmentChanged?.Invoke(dev, true);

            await HandleUrbLoopAsync(session);
        }
        finally
        {
            session.MarkClosed();
            try { sessionCts.Cancel(); } catch { }
            _sessions.TryRemove(busId, out _);
            DeviceAttachmentChanged?.Invoke(dev, false);
            Log($"P\u00E9riph\u00E9rique d\u00E9tach\u00E9 : {dev.BusId} [VID:{dev.VidHex} PID:{dev.PidHex}]");
        }
    }

    private static async Task SendImportErrorAsync(NetworkStream stream, CancellationToken ct)
    {
        byte[] errReply = new byte[8];
        BinaryPrimitives.WriteUInt16BigEndian(errReply.AsSpan(0, 2), UsbIpVersion);
        BinaryPrimitives.WriteUInt16BigEndian(errReply.AsSpan(2, 2), OpRepImport);
        BinaryPrimitives.WriteUInt32BigEndian(errReply.AsSpan(4, 4), 1);
        await stream.WriteAsync(errReply, ct);
    }

    private async Task HandleUrbLoopAsync(AttachedDeviceSession session)
    {
        VirtualUsbDevice dev = session.Device;
        NetworkStream stream = session.Stream;
        CancellationToken ct = session.Token;
        byte[] header = new byte[48];

        while (!ct.IsCancellationRequested)
        {
            if (!await ReadExactOrNullAsync(stream, header, ct))
                break;

            uint command = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0, 4));
            uint seqnum = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4, 4));

            if (command == CmdSubmit)
            {
                uint direction = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(12, 4));
                uint ep = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(16, 4));
                uint transferLength = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(24, 4));
                uint numPackets = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(32, 4));
                byte[] setup = header.AsSpan(40, 8).ToArray();

                if (transferLength > 1024 * 1024)
                {
                    Log($"Transfert trop grand ignor\u00E9 ({transferLength} octets).");
                    break;
                }

                byte[] outBuffer = Array.Empty<byte>();
                if (direction == 0 && transferLength > 0)
                {
                    outBuffer = new byte[transferLength];
                    if (!await ReadExactOrNullAsync(stream, outBuffer, ct))
                        break;
                }

                if (numPackets > 0 && numPackets != 0xFFFFFFFF && numPackets <= 1024)
                {
                    byte[] isoSkip = new byte[numPackets * 16];
                    if (!await ReadExactOrNullAsync(stream, isoSkip, ct))
                        break;
                }

                if (ep == 0)
                {
                    (int status, byte[]? data) = HandleControlTransfer(dev, direction, setup, outBuffer);
                    await SendRetSubmitAsync(session, seqnum, direction, transferLength, status, data, ct);
                }
                else if (ep == 1 && direction == 1 && IsHidProfile(dev.Profile))
                {
                    if (session.EnqueueInUrbOrTakeBufferedReport(seqnum, transferLength, out byte[]? pendingReport))
                        await SendRetSubmitAsync(session, seqnum, 1, transferLength, 0, pendingReport, ct);
                }
                else if (ep == 2 && direction == 0 && dev.IsStreamDeck)
                {
                    HandleStreamDeckOutputReport(dev, outBuffer);
                    await SendRetSubmitAsync(session, seqnum, 0, transferLength, 0, null, ct);
                }
                else
                {
                    await SendRetSubmitAsync(session, seqnum, direction, transferLength, ErrPipe, null, ct);
                }
            }
            else if (command == CmdUnlink)
            {
                uint unlinkSeqnum = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(20, 4));
                int unlinkStatus = session.TryCancelPendingInUrb(unlinkSeqnum) ? ErrConnReset : 0;
                await SendRetUnlinkAsync(session, seqnum, unlinkStatus, ct);
            }
            else
            {
                Log($"Commande URB inconnue : 0x{command:X8}");
                break;
            }
        }
    }

    private (int Status, byte[]? Data) HandleControlTransfer(
        VirtualUsbDevice dev, uint direction, byte[] setup, byte[] outBuffer)
    {
        byte bmRequestType = setup[0];
        byte bRequest = setup[1];
        ushort wValue = BinaryPrimitives.ReadUInt16LittleEndian(setup.AsSpan(2, 2));
        ushort wIndex = BinaryPrimitives.ReadUInt16LittleEndian(setup.AsSpan(4, 2));
        ushort wLength = BinaryPrimitives.ReadUInt16LittleEndian(setup.AsSpan(6, 2));
        int reqType = bmRequestType & 0x60;

        if (reqType == 0x00)
        {
            switch (bRequest)
            {
                case 0x00:
                    return (0, [0x00, 0x00]);
                case 0x01:
                case 0x03:
                case 0x05:
                    return (0, null);
                case 0x06:
                {
                    byte descType = (byte)(wValue >> 8);
                    byte descIndex = (byte)(wValue & 0xFF);

                    switch (descType)
                    {
                        case 0x01:
                            Log($"[{dev.BusId}] GET_DESCRIPTOR Device -> VID:{dev.VidHex} PID:{dev.PidHex}");
                            return (0, UsbDescriptors.BuildDeviceDescriptor(dev));
                        case 0x02:
                            Log($"[{dev.BusId}] GET_DESCRIPTOR Configuration (wLen={wLength})");
                            return (0, UsbDescriptors.BuildConfigurationDescriptor(dev));
                        case 0x03:
                        {
                            byte[]? strDesc = UsbDescriptors.BuildStringDescriptor(descIndex, dev);
                            if (strDesc is not null)
                                return (0, strDesc);
                            Log($"[{dev.BusId}] GET_DESCRIPTOR String[{descIndex}] inexistant -> STALL");
                            return (ErrPipe, null);
                        }
                        case 0x21 when IsHidProfile(dev.Profile):
                            return (0, UsbDescriptors.BuildHidDescriptor((ushort)UsbDescriptors.GetReportDescriptor(dev).Length));
                        case 0x22 when IsHidProfile(dev.Profile):
                            Log($"[{dev.BusId}] GET_DESCRIPTOR HID Report ({dev.ProfileLabel})");
                            return (0, UsbDescriptors.GetReportDescriptor(dev));
                        default:
                            Log($"[{dev.BusId}] GET_DESCRIPTOR non g\u00E9r\u00E9 (type=0x{descType:X2}, idx=0x{descIndex:X2}, wLen={wLength}) -> STALL");
                            return (ErrPipe, null);
                    }
                }
                case 0x08:
                    return (0, [dev.CurrentConfiguration]);
                case 0x09:
                    dev.CurrentConfiguration = (byte)(wValue & 0xFF);
                    Log($"[{dev.BusId}] SET_CONFIGURATION = {dev.CurrentConfiguration}");
                    return (0, null);
                case 0x0A:
                    return (0, [0x00]);
                case 0x0B:
                    return (0, null);
            }
        }
        else if (reqType == 0x20 && IsHidProfile(dev.Profile))
        {
            byte reportType = (byte)(wValue >> 8);
            byte reportId = (byte)(wValue & 0xFF);

            switch (bRequest)
            {
                case 0x01: // GET_REPORT
                    if (dev.IsStreamDeck)
                    {
                        StreamDeckPreset preset = dev.StreamDeckPreset!;

                        if (reportType == 1 && reportId == 0x01)
                        {
                            int totalInputs = preset.KeyCount + preset.TouchButtonCount;
                            return (0, preset.Protocol == StreamDeckProtocol.V2
                                ? UsbDescriptors.BuildV2KeyReport(dev.KeyStates, totalInputs)
                                : UsbDescriptors.BuildV1KeyReport(dev.KeyStates, preset.KeyCount));
                        }

                        if (reportType == 3)
                        {
                            byte[]? resp = preset.Protocol == StreamDeckProtocol.V2
                                ? reportId switch
                                {
                                    0x03 => UsbDescriptors.BuildV2CommandReport(0x08, dev.Brightness),
                                    0x04 => UsbDescriptors.BuildV2EmptyReport(0x04),
                                    0x05 => UsbDescriptors.BuildV2FirmwareReport(dev.FirmwareVersion),
                                    0x06 => UsbDescriptors.BuildV2SerialReport(dev.SerialNumber),
                                    0x08 => UsbDescriptors.BuildV2EmptyReport(0x08),
                                    _ => null
                                }
                                : reportId switch
                                {
                                    0x03 => UsbDescriptors.BuildV1SerialReport(dev.SerialNumber),
                                    0x04 => UsbDescriptors.BuildV1FirmwareReport(dev.FirmwareVersion),
                                    0x05 => UsbDescriptors.BuildV1BrightnessReport(dev.Brightness),
                                    0x0B => UsbDescriptors.BuildV1ResetReport(),
                                    _ => null
                                };

                            if (resp is not null)
                            {
                                if (wLength > resp.Length && wLength <= 64)
                                    Array.Resize(ref resp, wLength);

                                Log($"[{dev.BusId}] GET_REPORT Feature 0x{reportId:X2} (wLen={wLength}, ret={resp.Length}) -> {FormatHex(resp, 32)}");
                                return (0, resp);
                            }
                        }

                        Log($"[{dev.BusId}] GET_REPORT non g\u00E9r\u00E9 (bmReq=0x{bmRequestType:X2}, type={reportType}, id=0x{reportId:X2}, wIdx={wIndex}, wLen={wLength}) -> STALL");
                        return (ErrPipe, null);
                    }
                    return (0, new byte[Math.Min(Math.Max((int)wLength, 1), 8)]);

                case 0x09: // SET_REPORT
                    if (dev.IsStreamDeck)
                    {
                        Log($"[{dev.BusId}] SET_REPORT (type={reportType}, id=0x{reportId:X2}, wIdx={wIndex}, wLen={wLength}) <- {FormatHex(outBuffer, 24)}");
                        HandleStreamDeckSetReport(dev, reportType, reportId, outBuffer);
                    }
                    return (0, null);

                case 0x0A:
                case 0x0B:
                    return (0, null);

                case 0x02:
                case 0x03:
                    return (0, [0x00]);
            }
        }

        _ = direction;
        Log($"[{dev.BusId}] Requ\u00EAte contr\u00F4le non g\u00E9r\u00E9e : bmReq=0x{bmRequestType:X2}, bReq=0x{bRequest:X2}, wVal=0x{wValue:X4}, wIdx=0x{wIndex:X4}, wLen={wLength}, out={FormatHex(outBuffer)}");
        return (ErrPipe, null);
    }

    private void HandleStreamDeckSetReport(VirtualUsbDevice dev, byte reportType, byte reportId, byte[] data)
    {
        if (reportType == 2 || (data.Length > 0 && data[0] == 0x02))
        {
            HandleStreamDeckOutputReport(dev, data);
            return;
        }

        StreamDeckPreset preset = dev.StreamDeckPreset!;
        byte effectiveId = reportId != 0 ? reportId : (data.Length > 0 ? data[0] : (byte)0);

        if (preset.Protocol == StreamDeckProtocol.V2)
        {
            if (effectiveId == 0x03 && data.Length >= 2)
            {
                if (data[1] == 0x08 && data.Length >= 3)
                {
                    byte brightness = Math.Clamp(data[2], (byte)0, (byte)100);
                    dev.Brightness = brightness;
                    Log($"[{dev.BusId}] Luminosit\u00E9 d\u00E9finie \u00E0 {brightness} %");
                    BrightnessChanged?.Invoke(dev, brightness);
                }
                else if (data[1] == 0x02)
                {
                    dev.ResetCount++;
                    Log($"[{dev.BusId}] Reset Stream Deck demand\u00E9 (0x03 0x02)");
                    ResetRequested?.Invoke(dev);
                }
                else
                {
                    Log($"[{dev.BusId}] Commande V2 (0x03 0x{data[1]:X2}) acquitt\u00E9e.");
                }
            }
        }
        else
        {
            if (effectiveId == 0x05 && data.Length >= 6 &&
                data[1] == 0x55 && data[2] == 0xAA && data[3] == 0xD1 && data[4] == 0x01)
            {
                byte brightness = Math.Clamp(data[5], (byte)0, (byte)100);
                dev.Brightness = brightness;
                Log($"[{dev.BusId}] Luminosit\u00E9 d\u00E9finie \u00E0 {brightness} %");
                BrightnessChanged?.Invoke(dev, brightness);
            }
            else if (effectiveId == 0x0B && data.Length >= 2 && data[1] == 0x63)
            {
                dev.ResetCount++;
                Log($"[{dev.BusId}] Reset Stream Deck demand\u00E9 (0x0B 0x63)");
                ResetRequested?.Invoke(dev);
            }
        }
    }

    private void HandleStreamDeckOutputReport(VirtualUsbDevice dev, byte[] data)
    {
        if (data.Length < 4 || data[0] != 0x02)
            return;

        byte subType = data[1];
        if (subType == 0x01 && data.Length >= 6) // V1 / Mini (BMP)
        {
            bool isLast = data[4] != 0;
            int keyIndex = data[5] - 1;
            if (isLast)
            {
                dev.ImageCount++;
                ImageReceived?.Invoke(dev, keyIndex);
            }
        }
        else if (subType == 0x07 && data.Length >= 8) // V2 keys (JPEG)
        {
            bool isLast = data[3] != 0;
            int keyIndex = data[2];
            if (isLast)
            {
                dev.ImageCount++;
                ImageReceived?.Invoke(dev, keyIndex);
            }
        }
        else if (subType == 0x0B && data.Length >= 8) // Neo infobar
        {
            bool isLast = data[3] != 0;
            if (isLast)
            {
                dev.ImageCount++;
                ImageReceived?.Invoke(dev, -1);
            }
        }
        else if (subType == 0x0C && data.Length >= 16) // Plus LCD strip
        {
            bool isLast = data[10] != 0;
            if (isLast)
            {
                dev.ImageCount++;
                ImageReceived?.Invoke(dev, -1);
            }
        }
    }

    private static string FormatHex(byte[]? data, int maxBytes = 20)
    {
        if (data is null || data.Length == 0)
            return "(vide)";
        int len = Math.Min(data.Length, maxBytes);
        string hex = Convert.ToHexString(data.AsSpan(0, len));
        return data.Length > maxBytes ? $"{hex}... ({data.Length} octets)" : hex;
    }

    private static void WriteUsbDeviceStruct(Span<byte> dest, VirtualUsbDevice dev, bool includeInterfaces)
    {
        dest.Clear();

        byte[] pathBytes = Encoding.ASCII.GetBytes(dev.Path);
        pathBytes.AsSpan(0, Math.Min(pathBytes.Length, 255)).CopyTo(dest[..256]);

        byte[] busIdBytes = Encoding.ASCII.GetBytes(dev.BusId);
        busIdBytes.AsSpan(0, Math.Min(busIdBytes.Length, 31)).CopyTo(dest.Slice(256, 32));

        BinaryPrimitives.WriteUInt32BigEndian(dest.Slice(288, 4), dev.BusNum);
        BinaryPrimitives.WriteUInt32BigEndian(dest.Slice(292, 4), dev.DevNum);
        BinaryPrimitives.WriteUInt32BigEndian(dest.Slice(296, 4), 2); // USB_SPEED_FULL

        BinaryPrimitives.WriteUInt16BigEndian(dest.Slice(300, 2), dev.VendorId);
        BinaryPrimitives.WriteUInt16BigEndian(dest.Slice(302, 2), dev.ProductId);
        BinaryPrimitives.WriteUInt16BigEndian(dest.Slice(304, 2), 0x0100);

        dest[306] = dev.DeviceClass;
        dest[307] = dev.DeviceSubClass;
        dest[308] = dev.DeviceProtocol;
        dest[309] = 1;
        dest[310] = 1;
        dest[311] = 1;

        if (includeInterfaces)
        {
            dest[312] = dev.InterfaceClass;
            dest[313] = dev.InterfaceSubClass;
            dest[314] = dev.InterfaceProtocol;
            dest[315] = 0;
        }
    }

    private static async Task SendRetSubmitAsync(
        AttachedDeviceSession session,
        uint seqnum,
        uint direction,
        uint transferLength,
        int status,
        byte[]? data,
        CancellationToken ct)
    {
        byte[] header = new byte[48];
        int actualLength = 0;

        if (status == 0)
        {
            actualLength = direction == 1
                ? Math.Min(data?.Length ?? 0, (int)transferLength)
                : (int)transferLength;
        }

        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0, 4), RetSubmit);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), seqnum);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(20, 4), status);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(24, 4), actualLength);

        await session.WriteLock.WaitAsync(ct);
        try
        {
            await session.Stream.WriteAsync(header, ct);
            if (direction == 1 && actualLength > 0 && data is not null)
                await session.Stream.WriteAsync(data.AsMemory(0, actualLength), ct);
        }
        finally
        {
            session.WriteLock.Release();
        }
    }

    private static async Task SendRetUnlinkAsync(
        AttachedDeviceSession session,
        uint seqnum,
        int status,
        CancellationToken ct)
    {
        byte[] header = new byte[48];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0, 4), RetUnlink);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), seqnum);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(20, 4), status);

        await session.WriteLock.WaitAsync(ct);
        try
        {
            await session.Stream.WriteAsync(header, ct);
        }
        finally
        {
            session.WriteLock.Release();
        }
    }

    private static async Task<bool> ReadExactOrNullAsync(NetworkStream stream, byte[] buffer, CancellationToken ct)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(total), ct);
            if (read == 0)
                return false;
            total += read;
        }
        return true;
    }

    private void Log(string message) => LogMessage?.Invoke(message);

    private sealed class AttachedDeviceSession(NetworkStream stream, VirtualUsbDevice device, CancellationToken token)
    {
        public NetworkStream Stream { get; } = stream;
        public VirtualUsbDevice Device { get; } = device;
        public CancellationToken Token { get; } = token;
        public SemaphoreSlim WriteLock { get; } = new(1, 1);

        private readonly object _stateLock = new();
        private readonly Queue<(uint Seqnum, uint MaxLength)> _pendingInQueue = new();
        private readonly HashSet<uint> _pendingInSet = new();
        private readonly Queue<byte[]> _bufferedReports = new();
        private bool _closed;

        public bool EnqueueInUrbOrTakeBufferedReport(uint seqnum, uint maxLength, out byte[]? report)
        {
            lock (_stateLock)
            {
                if (_bufferedReports.Count > 0)
                {
                    report = _bufferedReports.Dequeue();
                    return true;
                }

                if (!_closed)
                {
                    _pendingInQueue.Enqueue((seqnum, maxLength));
                    _pendingInSet.Add(seqnum);
                }

                report = null;
                return false;
            }
        }

        public bool TryClaimUrbOrBufferReport(byte[] report, out uint seqnum, out uint maxLength)
        {
            lock (_stateLock)
            {
                while (_pendingInQueue.Count > 0)
                {
                    var item = _pendingInQueue.Dequeue();
                    if (_pendingInSet.Remove(item.Seqnum))
                    {
                        seqnum = item.Seqnum;
                        maxLength = item.MaxLength;
                        return true;
                    }
                }

                if (!_closed)
                {
                    if (_bufferedReports.Count >= 32)
                        _bufferedReports.Dequeue();
                    _bufferedReports.Enqueue(report);
                }

                seqnum = 0;
                maxLength = 0;
                return false;
            }
        }

        public bool TryCancelPendingInUrb(uint seqnum)
        {
            lock (_stateLock)
                return _pendingInSet.Remove(seqnum);
        }

        public void MarkClosed()
        {
            lock (_stateLock)
            {
                _closed = true;
                _pendingInQueue.Clear();
                _pendingInSet.Clear();
                _bufferedReports.Clear();
            }
        }
    }
}