namespace UsbVirtualizer.Models;

public enum StreamDeckProtocol
{
    V1Original,
    Mini,
    V2
}

public sealed record StreamDeckPreset(
    string Id,
    string Name,
    string ShortName,
    ushort ProductId,
    StreamDeckProtocol Protocol,
    int Columns,
    int Rows,
    int KeyCount,
    int DialCount = 0,
    int TouchButtonCount = 0,
    bool RightToLeftKeys = false,
    bool HasDisplay = true,
    string ProductString = "Stream Deck",
    string DefaultSerial = "AL12G1A00001",
    string DefaultFirmware = "1.03.000")
{
    public const ushort ElgatoVendorId = 0x0FD9;
    public string PidHex => $"{ProductId:X4}";
    public string ComboLabel => $"{Name} (0FD9:{PidHex})";

    public static readonly IReadOnlyList<StreamDeckPreset> All =
    [
        new(
            Id: "original_v1",
            Name: "Stream Deck Original (V1)",
            ShortName: "Stream Deck V1",
            ProductId: 0x0060,
            Protocol: StreamDeckProtocol.V1Original,
            Columns: 5, Rows: 3, KeyCount: 15,
            RightToLeftKeys: true,
            ProductString: "Stream Deck",
            DefaultSerial: "AL12G1A00001",
            DefaultFirmware: "1.03.000"),

        new(
            Id: "mini_v1",
            Name: "Stream Deck Mini (V1)",
            ShortName: "Stream Deck Mini",
            ProductId: 0x0063,
            Protocol: StreamDeckProtocol.Mini,
            Columns: 3, Rows: 2, KeyCount: 6,
            ProductString: "Stream Deck Mini",
            DefaultSerial: "BL12G1A00001",
            DefaultFirmware: "1.00.000"),

        new(
            Id: "mini_v2",
            Name: "Stream Deck Mini (V2)",
            ShortName: "Stream Deck Mini V2",
            ProductId: 0x0090,
            Protocol: StreamDeckProtocol.Mini,
            Columns: 3, Rows: 2, KeyCount: 6,
            ProductString: "Stream Deck Mini",
            DefaultSerial: "BL42G1A00001",
            DefaultFirmware: "1.03.000"),

        new(
            Id: "original_v2",
            Name: "Stream Deck Original V2",
            ShortName: "Stream Deck V2",
            ProductId: 0x006D,
            Protocol: StreamDeckProtocol.V2,
            Columns: 5, Rows: 3, KeyCount: 15,
            ProductString: "Stream Deck",
            DefaultSerial: "DL12G1A00001",
            DefaultFirmware: "1.03.000"),

        new(
            Id: "mk2",
            Name: "Stream Deck MK.2",
            ShortName: "Stream Deck MK.2",
            ProductId: 0x0080,
            Protocol: StreamDeckProtocol.V2,
            Columns: 5, Rows: 3, KeyCount: 15,
            ProductString: "Stream Deck MK.2",
            DefaultSerial: "DL22G1A00001",
            DefaultFirmware: "1.03.000"),

        new(
            Id: "mk2_scissor",
            Name: "Stream Deck MK.2 (Scissor Keys)",
            ShortName: "Stream Deck MK.2 Scissor",
            ProductId: 0x00A5,
            Protocol: StreamDeckProtocol.V2,
            Columns: 5, Rows: 3, KeyCount: 15,
            ProductString: "Stream Deck MK.2",
            DefaultSerial: "DL32G1A00001",
            DefaultFirmware: "1.03.000"),

        new(
            Id: "xl_v1",
            Name: "Stream Deck XL (V1)",
            ShortName: "Stream Deck XL",
            ProductId: 0x006C,
            Protocol: StreamDeckProtocol.V2,
            Columns: 8, Rows: 4, KeyCount: 32,
            ProductString: "Stream Deck XL",
            DefaultSerial: "CL12G1A00001",
            DefaultFirmware: "1.01.000"),

        new(
            Id: "xl_v2",
            Name: "Stream Deck XL (V2)",
            ShortName: "Stream Deck XL V2",
            ProductId: 0x008F,
            Protocol: StreamDeckProtocol.V2,
            Columns: 8, Rows: 4, KeyCount: 32,
            ProductString: "Stream Deck XL",
            DefaultSerial: "CL22G1A00001",
            DefaultFirmware: "1.03.000"),

        new(
            Id: "plus",
            Name: "Stream Deck +",
            ShortName: "Stream Deck +",
            ProductId: 0x0086,
            Protocol: StreamDeckProtocol.V2,
            Columns: 4, Rows: 2, KeyCount: 8, DialCount: 4,
            ProductString: "Stream Deck +",
            DefaultSerial: "A00SA2400001",
            DefaultFirmware: "2.00.000"),

        new(
            Id: "neo",
            Name: "Stream Deck Neo",
            ShortName: "Stream Deck Neo",
            ProductId: 0x009A,
            Protocol: StreamDeckProtocol.V2,
            Columns: 4, Rows: 2, KeyCount: 8, TouchButtonCount: 2,
            ProductString: "Stream Deck Neo",
            DefaultSerial: "A00NA4100001",
            DefaultFirmware: "1.00.000"),

        new(
            Id: "pedal",
            Name: "Stream Deck Pedal",
            ShortName: "Stream Deck Pedal",
            ProductId: 0x0084,
            Protocol: StreamDeckProtocol.V2,
            Columns: 3, Rows: 1, KeyCount: 3,
            HasDisplay: false,
            ProductString: "Stream Deck Pedal",
            DefaultSerial: "FL12G1A00001",
            DefaultFirmware: "1.00.000"),

        new(
            Id: "studio",
            Name: "Stream Deck Studio",
            ShortName: "Stream Deck Studio",
            ProductId: 0x00AA,
            Protocol: StreamDeckProtocol.V2,
            Columns: 8, Rows: 4, KeyCount: 32, DialCount: 2,
            ProductString: "Stream Deck Studio",
            DefaultSerial: "A00ST4200001",
            DefaultFirmware: "1.00.000")
    ];
}