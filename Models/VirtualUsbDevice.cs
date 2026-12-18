using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace UsbVirtualizer.Models;

public enum UsbDeviceProfile
{
    HidGeneric,
    StreamDeck,
    VendorSpecific,
    Custom
}

public class VirtualUsbDevice : INotifyPropertyChanged
{
    private bool _isAttached;
    private byte _brightness = 80;
    private int _resetCount;
    private int _imageCount;

    public uint BusNum { get; init; } = 1;
    public uint DevNum { get; init; }
    public string BusId => $"{BusNum}-{DevNum}";
    public string Path => $"/sys/devices/virtual/usbip/{BusId}";

    public ushort VendorId { get; init; }
    public ushort ProductId { get; init; }
    public string VidHex => $"{VendorId:X4}";
    public string PidHex => $"{ProductId:X4}";

    public string Manufacturer { get; init; } = "VirtualTech";
    public string Product { get; init; } = "P\u00E9riph\u00E9rique USB Virtuel";
    public string SerialNumber { get; init; } = "VT-0001";
    public string FirmwareVersion { get; init; } = "1.03.000";

    public UsbDeviceProfile Profile { get; init; } = UsbDeviceProfile.HidGeneric;
    public StreamDeckPreset? StreamDeckPreset { get; init; }

    public byte DeviceClass { get; init; }
    public byte DeviceSubClass { get; init; }
    public byte DeviceProtocol { get; init; }
    public byte InterfaceClass { get; init; }
    public byte InterfaceSubClass { get; init; }
    public byte InterfaceProtocol { get; init; }

    public byte CurrentConfiguration { get; set; }

    public bool[] KeyStates { get; init; } = new bool[32];
    public bool[] DialStates { get; init; } = new bool[8];

    public bool IsStreamDeck => Profile == UsbDeviceProfile.StreamDeck && StreamDeckPreset is not null;

    public string ProfileLabel => Profile switch
    {
        UsbDeviceProfile.HidGeneric => "HID G\u00E9n\u00E9rique (0x03)",
        UsbDeviceProfile.StreamDeck when StreamDeckPreset is not null =>
            $"{StreamDeckPreset.ShortName} ({VidHex}:{PidHex})",
        UsbDeviceProfile.VendorSpecific => "Vendor-Specific (0xFF)",
        _ => $"Personnalis\u00E9 (0x{InterfaceClass:X2})"
    };

    public bool IsAttached
    {
        get => _isAttached;
        set
        {
            if (_isAttached == value) return;
            _isAttached = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
        }
    }

    public byte Brightness
    {
        get => _brightness;
        set
        {
            byte clamped = Math.Clamp(value, (byte)0, (byte)100);
            if (_brightness == clamped) return;
            _brightness = clamped;
            OnPropertyChanged();
        }
    }

    public int ResetCount
    {
        get => _resetCount;
        set
        {
            if (_resetCount == value) return;
            _resetCount = value;
            OnPropertyChanged();
        }
    }

    public int ImageCount
    {
        get => _imageCount;
        set
        {
            if (_imageCount == value) return;
            _imageCount = value;
            OnPropertyChanged();
        }
    }

    public string StatusText => IsAttached ? "Attach\u00E9 (Windows)" : "En attente";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}