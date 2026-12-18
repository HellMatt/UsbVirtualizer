using System.Buffers.Binary;
using System.Text;
using UsbVirtualizer.Models;

namespace UsbVirtualizer.UsbIp;

public static class UsbDescriptors
{
    public static readonly byte[] HidReportDescriptor =
    [
        0x06, 0x00, 0xFF, // Usage Page (Vendor Defined 0xFF00)
        0x09, 0x01,       // Usage (0x01)
        0xA1, 0x01,       // Collection (Application)
        0x15, 0x00,       //   Logical Minimum (0)
        0x26, 0xFF, 0x00, //   Logical Maximum (255)
        0x75, 0x08,       //   Report Size (8 bits)
        0x95, 0x08,       //   Report Count (8 octets)
        0x09, 0x01,       //   Usage (0x01)
        0x81, 0x02,       //   Input (Data, Var, Abs)
        0xC0              // End Collection
    ];

    public static readonly byte[] StreamDeckV1ReportDescriptor = BuildV1ReportDescriptor(0x1FFE); // 1 + 8190 = 8191
    public static readonly byte[] StreamDeckMiniReportDescriptor = BuildV1ReportDescriptor(0x03FF); // 1 + 1023 = 1024

    public static readonly byte[] StreamDeckV2ReportDescriptor =
    [
        0x05, 0x0C,       // Usage Page (Consumer)
        0x09, 0x01,       // Usage (Consumer Control)
        0xA1, 0x01,       // Collection (Application)

        // Report ID 0x01 - Input: 1 + 511 = 512 octets
        0x85, 0x01,
        0x09, 0x00,
        0x15, 0x00,
        0x26, 0xFF, 0x00,
        0x75, 0x08,
        0x96, 0xFF, 0x01, // 511
        0x81, 0x02,

        // Report ID 0x02 - Output: 1 + 1023 = 1024 octets
        0x85, 0x02,
        0x09, 0x00,
        0x15, 0x00,
        0x26, 0xFF, 0x00,
        0x75, 0x08,
        0x96, 0xFF, 0x03, // 1023
        0x91, 0x02,

        // Report ID 0x03 - Feature (reset / luminosite): 32 octets
        0x85, 0x03,
        0x09, 0x00,
        0x15, 0x00,
        0x26, 0xFF, 0x00,
        0x75, 0x08,
        0x95, 0x1F,
        0xB1, 0x02,

        // Report ID 0x04 - Feature (aux / bootloader): 32 octets
        0x85, 0x04,
        0x09, 0x00,
        0x15, 0x00,
        0x26, 0xFF, 0x00,
        0x75, 0x08,
        0x95, 0x1F,
        0xB1, 0x02,

        // Report ID 0x05 - Feature (firmware version): 32 octets
        0x85, 0x05,
        0x09, 0x00,
        0x15, 0x00,
        0x26, 0xFF, 0x00,
        0x75, 0x08,
        0x95, 0x1F,
        0xB1, 0x02,

        // Report ID 0x06 - Feature (serial number): 32 octets
        0x85, 0x06,
        0x09, 0x00,
        0x15, 0x00,
        0x26, 0xFF, 0x00,
        0x75, 0x08,
        0x95, 0x1F,
        0xB1, 0x02,

        // Report ID 0x08 - Feature (unit / idle info): 32 octets
        0x85, 0x08,
        0x09, 0x00,
        0x15, 0x00,
        0x26, 0xFF, 0x00,
        0x75, 0x08,
        0x95, 0x1F,
        0xB1, 0x02,

        0xC0
    ];

    private static byte[] BuildV1ReportDescriptor(ushort outputPayloadLen)
    {
        byte outLo = (byte)(outputPayloadLen & 0xFF);
        byte outHi = (byte)((outputPayloadLen >> 8) & 0xFF);

        return
        [
            0x05, 0x0C,       // Usage Page (Consumer)
            0x09, 0x01,       // Usage (Consumer Control)
            0xA1, 0x01,       // Collection (Application)

            // Report ID 0x01 - Input: 1 + 16 = 17 octets
            0x85, 0x01,
            0x09, 0x00,
            0x15, 0x00,
            0x26, 0xFF, 0x00,
            0x75, 0x08,
            0x95, 0x10,
            0x81, 0x02,

            // Report ID 0x02 - Output: 1 + outputPayloadLen octets
            0x85, 0x02,
            0x09, 0x00,
            0x15, 0x00,
            0x26, 0xFF, 0x00,
            0x75, 0x08,
            0x96, outLo, outHi,
            0x91, 0x02,

            // Report ID 0x03 - Feature (serial): 17 octets
            0x85, 0x03,
            0x09, 0x00,
            0x15, 0x00,
            0x26, 0xFF, 0x00,
            0x75, 0x08,
            0x95, 0x10,
            0xB1, 0x02,

            // Report ID 0x04 - Feature (firmware): 17 octets
            0x85, 0x04,
            0x09, 0x00,
            0x15, 0x00,
            0x26, 0xFF, 0x00,
            0x75, 0x08,
            0x95, 0x10,
            0xB1, 0x02,

            // Report ID 0x05 - Feature (luminosite): 17 octets
            0x85, 0x05,
            0x09, 0x00,
            0x15, 0x00,
            0x26, 0xFF, 0x00,
            0x75, 0x08,
            0x95, 0x10,
            0xB1, 0x02,

            // Report ID 0x0B - Feature (reset): 17 octets
            0x85, 0x0B,
            0x09, 0x00,
            0x15, 0x00,
            0x26, 0xFF, 0x00,
            0x75, 0x08,
            0x95, 0x10,
            0xB1, 0x02,

            0xC0
        ];
    }

    public static byte[] GetReportDescriptor(VirtualUsbDevice dev)
    {
        if (!dev.IsStreamDeck)
            return HidReportDescriptor;

        return dev.StreamDeckPreset!.Protocol switch
        {
            StreamDeckProtocol.V1Original => StreamDeckV1ReportDescriptor,
            StreamDeckProtocol.Mini => StreamDeckMiniReportDescriptor,
            StreamDeckProtocol.V2 => StreamDeckV2ReportDescriptor,
            _ => HidReportDescriptor
        };
    }

    public static byte[] BuildDeviceDescriptor(VirtualUsbDevice dev)
    {
        byte[] desc = new byte[18];
        desc[0] = 18;
        desc[1] = 0x01; // DEVICE
        BinaryPrimitives.WriteUInt16LittleEndian(desc.AsSpan(2, 2), 0x0200);
        desc[4] = dev.DeviceClass;
        desc[5] = dev.DeviceSubClass;
        desc[6] = dev.DeviceProtocol;
        desc[7] = 64;
        BinaryPrimitives.WriteUInt16LittleEndian(desc.AsSpan(8, 2), dev.VendorId);
        BinaryPrimitives.WriteUInt16LittleEndian(desc.AsSpan(10, 2), dev.ProductId);
        BinaryPrimitives.WriteUInt16LittleEndian(desc.AsSpan(12, 2), 0x0100);
        desc[14] = 1;
        desc[15] = 2;
        desc[16] = 3;
        desc[17] = 1;
        return desc;
    }

    public static byte[] BuildHidDescriptor(ushort reportLen)
    {
        byte[] hid = new byte[9];
        hid[0] = 9;
        hid[1] = 0x21; // HID
        BinaryPrimitives.WriteUInt16LittleEndian(hid.AsSpan(2, 2), 0x0111);
        hid[4] = 0x00;
        hid[5] = 0x01;
        hid[6] = 0x22; // Report
        BinaryPrimitives.WriteUInt16LittleEndian(hid.AsSpan(7, 2), reportLen);
        return hid;
    }

    public static byte[] BuildConfigurationDescriptor(VirtualUsbDevice dev)
    {
        if (dev.IsStreamDeck)
        {
            byte[] hid = BuildHidDescriptor((ushort)GetReportDescriptor(dev).Length);
            const ushort totalLen = 9 + 9 + 9 + 7 + 7; // 41 octets
            byte[] cfg = new byte[totalLen];

            cfg[0] = 9;
            cfg[1] = 0x02;
            BinaryPrimitives.WriteUInt16LittleEndian(cfg.AsSpan(2, 2), totalLen);
            cfg[4] = 1;
            cfg[5] = 1;
            cfg[6] = 0;
            cfg[7] = 0x80;
            cfg[8] = 250; // 500 mA

            cfg[9] = 9;
            cfg[10] = 0x04;
            cfg[11] = 0;
            cfg[12] = 0;
            cfg[13] = 2; // EP1 IN + EP2 OUT
            cfg[14] = 0x03; // HID
            cfg[15] = 0x00;
            cfg[16] = 0x00;
            cfg[17] = 0;

            Buffer.BlockCopy(hid, 0, cfg, 18, 9);

            // EP1 IN (Interrupt)
            cfg[27] = 7;
            cfg[28] = 0x05;
            cfg[29] = 0x81;
            cfg[30] = 0x03;
            BinaryPrimitives.WriteUInt16LittleEndian(cfg.AsSpan(31, 2), 64);
            cfg[33] = 1;

            // EP2 OUT (Interrupt)
            cfg[34] = 7;
            cfg[35] = 0x05;
            cfg[36] = 0x02;
            cfg[37] = 0x03;
            BinaryPrimitives.WriteUInt16LittleEndian(cfg.AsSpan(38, 2), 64);
            cfg[40] = 1;

            return cfg;
        }
        else if (dev.Profile == UsbDeviceProfile.HidGeneric)
        {
            byte[] hid = BuildHidDescriptor((ushort)HidReportDescriptor.Length);
            const ushort totalLen = 9 + 9 + 9 + 7; // 34 octets
            byte[] cfg = new byte[totalLen];

            cfg[0] = 9;
            cfg[1] = 0x02;
            BinaryPrimitives.WriteUInt16LittleEndian(cfg.AsSpan(2, 2), totalLen);
            cfg[4] = 1;
            cfg[5] = 1;
            cfg[6] = 0;
            cfg[7] = 0x80;
            cfg[8] = 50;

            cfg[9] = 9;
            cfg[10] = 0x04;
            cfg[11] = 0;
            cfg[12] = 0;
            cfg[13] = 1;
            cfg[14] = 0x03;
            cfg[15] = 0x00;
            cfg[16] = 0x00;
            cfg[17] = 0;

            Buffer.BlockCopy(hid, 0, cfg, 18, 9);

            cfg[27] = 7;
            cfg[28] = 0x05;
            cfg[29] = 0x81;
            cfg[30] = 0x03;
            BinaryPrimitives.WriteUInt16LittleEndian(cfg.AsSpan(31, 2), 8);
            cfg[33] = 10;

            return cfg;
        }
        else
        {
            const ushort totalLen = 9 + 9; // 18 octets
            byte[] cfg = new byte[totalLen];

            cfg[0] = 9;
            cfg[1] = 0x02;
            BinaryPrimitives.WriteUInt16LittleEndian(cfg.AsSpan(2, 2), totalLen);
            cfg[4] = 1;
            cfg[5] = 1;
            cfg[6] = 0;
            cfg[7] = 0x80;
            cfg[8] = 50;

            cfg[9] = 9;
            cfg[10] = 0x04;
            cfg[11] = 0;
            cfg[12] = 0;
            cfg[13] = 0;
            cfg[14] = dev.InterfaceClass;
            cfg[15] = dev.InterfaceSubClass;
            cfg[16] = dev.InterfaceProtocol;
            cfg[17] = 0;

            return cfg;
        }
    }

    public static byte[]? BuildStringDescriptor(byte index, VirtualUsbDevice dev)
    {
        if (index == 0)
            return [0x04, 0x03, 0x09, 0x04];

        string? value = index switch
        {
            1 => dev.Manufacturer,
            2 => dev.Product,
            3 => dev.SerialNumber,
            _ => null
        };

        if (value is null)
            return null;

        if (value.Length > 120)
            value = value[..120];

        byte[] utf16 = Encoding.Unicode.GetBytes(value);
        byte[] desc = new byte[2 + utf16.Length];
        desc[0] = (byte)desc.Length;
        desc[1] = 0x03;
        Buffer.BlockCopy(utf16, 0, desc, 2, utf16.Length);
        return desc;
    }

    // --- V1 / Mini (17 octets) ---
    public static byte[] BuildV1KeyReport(bool[] keyStates, int keyCount)
    {
        byte[] report = new byte[17];
        report[0] = 0x01;
        int count = Math.Min(Math.Min(keyStates.Length, keyCount), 15);
        for (int i = 0; i < count; i++)
            report[1 + i] = keyStates[i] ? (byte)1 : (byte)0;
        return report;
    }

    public static byte[] BuildV1SerialReport(string serial)
    {
        byte[] report = new byte[17];
        report[0] = 0x03;
        string trimmed = serial.Length > 12 ? serial[..12] : serial;
        byte[] ascii = Encoding.ASCII.GetBytes(trimmed);
        Buffer.BlockCopy(ascii, 0, report, 5, ascii.Length);
        return report;
    }

    public static byte[] BuildV1FirmwareReport(string version)
    {
        byte[] report = new byte[17];
        report[0] = 0x04;
        string trimmed = version.Length > 12 ? version[..12] : version;
        byte[] ascii = Encoding.ASCII.GetBytes(trimmed);
        Buffer.BlockCopy(ascii, 0, report, 5, ascii.Length);
        return report;
    }

    public static byte[] BuildV1BrightnessReport(byte percent)
    {
        byte[] report = new byte[17];
        report[0] = 0x05;
        report[1] = 0x55;
        report[2] = 0xAA;
        report[3] = 0xD1;
        report[4] = 0x01;
        report[5] = Math.Clamp(percent, (byte)0, (byte)100);
        return report;
    }

    public static byte[] BuildV1ResetReport()
    {
        byte[] report = new byte[17];
        report[0] = 0x0B;
        report[1] = 0x63;
        return report;
    }

    // --- V2 / MK.2 / XL / Pedal / Plus / Neo / Studio (32 / 512 octets) ---
    public static byte[] BuildV2KeyReport(bool[] keyStates, int totalInputs)
    {
        byte[] report = new byte[512];
        report[0] = 0x01;
        report[1] = 0x00;
        int count = Math.Min(Math.Min(keyStates.Length, totalInputs), 508);
        report[2] = (byte)(count & 0xFF);
        report[3] = (byte)((count >> 8) & 0xFF);
        for (int i = 0; i < count; i++)
            report[4 + i] = keyStates[i] ? (byte)1 : (byte)0;
        return report;
    }

    public static byte[] BuildV2DialPressReport(bool[] dialStates, int dialCount)
    {
        byte[] report = new byte[512];
        report[0] = 0x01;
        report[1] = 0x03;
        report[2] = (byte)(dialCount + 1);
        report[3] = 0x00;
        report[4] = 0x00; // 0 = pression
        int count = Math.Min(dialStates.Length, dialCount);
        for (int i = 0; i < count; i++)
            report[5 + i] = dialStates[i] ? (byte)1 : (byte)0;
        return report;
    }

    public static byte[] BuildV2DialRotateReport(int dialCount, int dialIndex, sbyte delta)
    {
        byte[] report = new byte[512];
        report[0] = 0x01;
        report[1] = 0x03;
        report[2] = (byte)(dialCount + 1);
        report[3] = 0x00;
        report[4] = 0x01; // 1 = rotation
        if (dialIndex >= 0 && dialIndex < dialCount)
            report[5 + dialIndex] = unchecked((byte)delta);
        return report;
    }

    public static byte[] BuildV2CommandReport(byte subCmd, byte value)
    {
        byte[] report = new byte[32];
        report[0] = 0x03;
        report[1] = subCmd;
        report[2] = value;
        return report;
    }

    public static byte[] BuildV2FirmwareReport(string version)
    {
        byte[] report = new byte[32];
        report[0] = 0x05;
        string trimmed = version.Length > 26 ? version[..26] : version;
        byte[] ascii = Encoding.ASCII.GetBytes(trimmed);
        Buffer.BlockCopy(ascii, 0, report, 6, ascii.Length);
        return report;
    }

    public static byte[] BuildV2SerialReport(string serial)
    {
        byte[] report = new byte[32];
        report[0] = 0x06;
        string trimmed = serial.Length > 30 ? serial[..30] : serial;
        byte[] ascii = Encoding.ASCII.GetBytes(trimmed);
        report[1] = (byte)ascii.Length;
        Buffer.BlockCopy(ascii, 0, report, 2, ascii.Length);
        return report;
    }

    public static byte[] BuildV2EmptyReport(byte reportId)
    {
        byte[] report = new byte[32];
        report[0] = reportId;
        return report;
    }
}