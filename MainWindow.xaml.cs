using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using UsbVirtualizer.Models;
using UsbVirtualizer.UsbIp;

namespace UsbVirtualizer;

public partial class MainWindow : Window
{
    private sealed record ProfileOption(string DisplayName, UsbDeviceProfile Profile, StreamDeckPreset? Preset = null);

    private readonly ObservableCollection<VirtualUsbDevice> _devices = new();
    private readonly List<ProfileOption> _profileOptions = [];
    private readonly UsbIpServer _server = new();
    private uint _nextDevNum = 1;
    private string? _renderedPresetId;

    public MainWindow()
    {
        InitializeComponent();
        GridDevices.ItemsSource = _devices;

        string defaultUsbIp = @"C:\Program Files\USBip\usbip.exe";
        if (File.Exists(defaultUsbIp))
            TxtUsbIpPath.Text = defaultUsbIp;

        _profileOptions.Add(new("HID G\u00E9n\u00E9rique (0x03) \u2014 sans pilote", UsbDeviceProfile.HidGeneric));
        foreach (StreamDeckPreset preset in StreamDeckPreset.All)
            _profileOptions.Add(new($"Elgato {preset.ComboLabel}", UsbDeviceProfile.StreamDeck, preset));
        _profileOptions.Add(new("Vendor-Specific (0xFF)", UsbDeviceProfile.VendorSpecific));
        _profileOptions.Add(new("Personnalis\u00E9 (codes hex)", UsbDeviceProfile.Custom));

        CmbProfile.ItemsSource = _profileOptions;
        CmbProfile.SelectedIndex = 1; // Stream Deck Original V1 par defaut

        _server.LogMessage += msg => Dispatcher.Invoke(() => AppendLog(msg));
        _server.DeviceAttachmentChanged += (dev, attached) =>
            Dispatcher.Invoke(() =>
            {
                dev.IsAttached = attached;
                RefreshStreamDeckPanel();
            });
        _server.BrightnessChanged += (_, _) => Dispatcher.Invoke(RefreshStreamDeckPanel);
        _server.ResetRequested += _ => Dispatcher.Invoke(RefreshStreamDeckPanel);
        _server.ImageReceived += (_, _) => Dispatcher.Invoke(RefreshStreamDeckPanel);

        Closing += (_, _) => _server.Stop();
        AppendLog("Pr\u00EAt. Choisissez un profil Stream Deck (ou un VID/PID libre), ajoutez le p\u00E9riph\u00E9rique puis cliquez sur \u00AB Attacher dans Windows \u00BB.");
    }

    private void CmbProfile_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PanelCustomClass is null || PanelFirmware is null || CmbProfile.SelectedItem is not ProfileOption opt)
            return;

        PanelCustomClass.IsEnabled = opt.Profile == UsbDeviceProfile.Custom;
        PanelFirmware.IsEnabled = opt.Profile == UsbDeviceProfile.StreamDeck;

        if (opt.Profile == UsbDeviceProfile.StreamDeck && opt.Preset is not null)
        {
            TxtVid.Text = $"{StreamDeckPreset.ElgatoVendorId:X4}";
            TxtPid.Text = opt.Preset.PidHex;
            TxtManufacturer.Text = "Elgato Systems";
            TxtProduct.Text = opt.Preset.ProductString;
            TxtSerial.Text = opt.Preset.DefaultSerial;
            TxtFirmware.Text = opt.Preset.DefaultFirmware;
        }
    }

    private void GridDevices_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => RefreshStreamDeckPanel();

    private void BuildStreamDeckControls(StreamDeckPreset preset)
    {
        if (_renderedPresetId == preset.Id)
            return;

        _renderedPresetId = preset.Id;
        GridSdKeys.Children.Clear();
        GridSdKeys.Rows = preset.Rows;
        GridSdKeys.Columns = preset.Columns;

        bool isPedal = preset.Id == "pedal";
        string prefix = isPedal ? "P" : "T";
        double fontSize = preset.KeyCount > 20 ? 9.5 : 11;

        for (int row = 0; row < preset.Rows; row++)
        {
            for (int col = 0; col < preset.Columns; col++)
            {
                int mappedCol = preset.RightToLeftKeys ? (preset.Columns - 1 - col) : col;
                int keyIdx = (row * preset.Columns) + mappedCol;
                if (keyIdx >= preset.KeyCount)
                    continue;

                Button btn = CreateInteractiveKeyButton($"{prefix}{keyIdx}", keyIdx, fontSize);
                GridSdKeys.Children.Add(btn);
            }
        }

        PanelExtra.Children.Clear();
        if (preset.TouchButtonCount > 0)
        {
            for (int t = 0; t < preset.TouchButtonCount; t++)
            {
                int idx = preset.KeyCount + t;
                Button btn = CreateInteractiveKeyButton($"Tactile {t + 1}", idx, 10);
                btn.Padding = new Thickness(10, 2, 10, 2);
                btn.Margin = new Thickness(0, 0, 6, 0);
                PanelExtra.Children.Add(btn);
            }
            PanelExtra.Visibility = Visibility.Visible;
        }
        else if (preset.DialCount > 0)
        {
            for (int d = 0; d < preset.DialCount; d++)
            {
                int dialIdx = d;
                StackPanel group = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0) };

                Button btnMinus = new() { Content = "-", Tag = dialIdx, Width = 22, FontSize = 10, Margin = new Thickness(0, 0, 1, 0) };
                btnMinus.Click += async (_, _) => await RotateSelectedDialAsync(dialIdx, -1);

                Button btnPress = new() { Content = $"M{dialIdx + 1}", Tag = dialIdx, Width = 34, FontSize = 10, Margin = new Thickness(0, 0, 1, 0) };
                btnPress.PreviewMouseLeftButtonDown += async (_, _) => await SetSelectedDialStateAsync(dialIdx, true);
                btnPress.PreviewMouseLeftButtonUp += async (_, _) => await SetSelectedDialStateAsync(dialIdx, false);

                Button btnPlus = new() { Content = "+", Tag = dialIdx, Width = 22, FontSize = 10 };
                btnPlus.Click += async (_, _) => await RotateSelectedDialAsync(dialIdx, 1);

                group.Children.Add(btnMinus);
                group.Children.Add(btnPress);
                group.Children.Add(btnPlus);
                PanelExtra.Children.Add(group);
            }
            PanelExtra.Visibility = Visibility.Visible;
        }
        else
        {
            PanelExtra.Visibility = Visibility.Collapsed;
        }
    }

    private Button CreateInteractiveKeyButton(string label, int keyIdx, double fontSize)
    {
        Button btn = new()
        {
            Content = label,
            Tag = keyIdx,
            Margin = new Thickness(2),
            FontFamily = new FontFamily("Consolas"),
            FontSize = fontSize,
            Background = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
            BorderThickness = new Thickness(1)
        };

        btn.PreviewMouseLeftButtonDown += SdKey_MouseDown;
        btn.PreviewMouseLeftButtonUp += SdKey_MouseUp;
        btn.MouseLeave += SdKey_MouseLeave;
        return btn;
    }

    private void RefreshStreamDeckPanel()
    {
        if (GridDevices.SelectedItem is VirtualUsbDevice dev && dev.IsStreamDeck)
        {
            StreamDeckPreset preset = dev.StreamDeckPreset!;
            BuildStreamDeckControls(preset);

            PanelStreamDeckTest.IsEnabled = true;
            TxtSdTestTitle.Text = $"Test {preset.ShortName} ({preset.Columns}\u00D7{preset.Rows})";
            TxtSdBrightness.Text = preset.HasDisplay ? $"Lum. : {dev.Brightness} %" : "Lum. : N/A";
            TxtSdResets.Text = $"Resets : {dev.ResetCount}";
            TxtSdImages.Text = preset.HasDisplay ? $"Images : {dev.ImageCount}" : "Sans \u00E9cran";
            TxtSdStatus.Text = dev.IsAttached
                ? $"{dev.BusId} pr\u00EAt \u2014 maintenez une touche"
                : $"{dev.BusId} en attente d'attachement";
        }
        else
        {
            PanelStreamDeckTest.IsEnabled = false;
            TxtSdTestTitle.Text = "Test Stream Deck";
            TxtSdBrightness.Text = "Lum. : -- %";
            TxtSdResets.Text = "Resets : 0";
            TxtSdImages.Text = "Images : 0";
            TxtSdStatus.Text = "S\u00E9lectionnez un Stream Deck";
            PanelExtra.Visibility = Visibility.Collapsed;
        }
    }

    private async void SdKey_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Button btn && btn.Tag is int keyIdx)
        {
            btn.Background = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB));
            btn.Foreground = Brushes.White;
            await SetSelectedKeyStateAsync(keyIdx, true);
        }
    }

    private async void SdKey_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is Button btn && btn.Tag is int keyIdx)
        {
            btn.Background = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0));
            btn.Foreground = Brushes.Black;
            await SetSelectedKeyStateAsync(keyIdx, false);
        }
    }

    private async void SdKey_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is Button btn && btn.Tag is int keyIdx &&
            GridDevices.SelectedItem is VirtualUsbDevice dev && dev.IsStreamDeck &&
            keyIdx < dev.KeyStates.Length && dev.KeyStates[keyIdx])
        {
            btn.Background = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0));
            btn.Foreground = Brushes.Black;
            await SetSelectedKeyStateAsync(keyIdx, false);
        }
    }

    private async void BtnTestKey0_Click(object sender, RoutedEventArgs e)
    {
        if (GridDevices.SelectedItem is not VirtualUsbDevice dev || !dev.IsStreamDeck)
            return;

        await SetSelectedKeyStateAsync(0, true);
        await Task.Delay(250);
        await SetSelectedKeyStateAsync(0, false);
    }

    private async Task SetSelectedKeyStateAsync(int keyIdx, bool pressed)
    {
        if (GridDevices.SelectedItem is not VirtualUsbDevice dev || !dev.IsStreamDeck)
            return;

        if (keyIdx < 0 || keyIdx >= dev.KeyStates.Length || dev.KeyStates[keyIdx] == pressed)
            return;

        try
        {
            bool sent = await _server.SendStreamDeckKeyStateAsync(dev, keyIdx, pressed);
            if (sent && dev.IsAttached)
                AppendLog($"[{dev.BusId}] Touche T{keyIdx} -> {(pressed ? "ENFONC\u00C9E" : "REL\u00C2CH\u00C9E")}");
        }
        catch (Exception ex)
        {
            AppendLog($"Erreur envoi touche T{keyIdx} : {ex.Message}");
        }
    }

    private async Task SetSelectedDialStateAsync(int dialIdx, bool pressed)
    {
        if (GridDevices.SelectedItem is not VirtualUsbDevice dev || !dev.IsStreamDeck)
            return;

        if (dev.DialStates[dialIdx] == pressed)
            return;

        bool sent = await _server.SendStreamDeckDialPressAsync(dev, dialIdx, pressed);
        if (sent && dev.IsAttached)
            AppendLog($"[{dev.BusId}] Molette M{dialIdx + 1} -> {(pressed ? "ENFONC\u00C9E" : "REL\u00C2CH\u00C9E")}");
    }

    private async Task RotateSelectedDialAsync(int dialIdx, sbyte delta)
    {
        if (GridDevices.SelectedItem is not VirtualUsbDevice dev || !dev.IsStreamDeck)
            return;

        bool sent = await _server.SendStreamDeckDialRotateAsync(dev, dialIdx, delta);
        if (sent && dev.IsAttached)
            AppendLog($"[{dev.BusId}] Molette M{dialIdx + 1} rotation {(delta > 0 ? "+1" : "-1")}");
    }

    private void BtnBrowseUsbIp_Click(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dlg = new()
        {
            Title = "Localiser usbip.exe (fourni avec usbip-win2)",
            Filter = "Ex\u00E9cutable (usbip.exe)|usbip.exe|Tous les ex\u00E9cutables (*.exe)|*.exe"
        };

        if (dlg.ShowDialog() == true)
            TxtUsbIpPath.Text = dlg.FileName;
    }

    private void BtnToggleServer_Click(object sender, RoutedEventArgs e)
    {
        if (_server.IsRunning)
        {
            _server.Stop();
            BtnToggleServer.Content = "D\u00E9marrer le serveur";
            BtnToggleServer.Background = new SolidColorBrush(Color.FromRgb(0x05, 0x96, 0x69));
            return;
        }

        if (!int.TryParse(TxtPort.Text.Trim(), out int port) || port < 1 || port > 65535)
        {
            MessageBox.Show("Port TCP invalide (1 \u00E0 65535).", "Erreur", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            _server.Start(port);
            BtnToggleServer.Content = "Arr\u00EAter le serveur";
            BtnToggleServer.Background = Brushes.Crimson;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Impossible de d\u00E9marrer le serveur sur le port {port} :\n{ex.Message}",
                "Erreur serveur", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnAddDevice_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParseHex16(TxtVid.Text, out ushort vid) || !TryParseHex16(TxtPid.Text, out ushort pid))
        {
            MessageBox.Show("Le VID et le PID doivent \u00EAtre des valeurs hexad\u00E9cimales de 1 \u00E0 4 chiffres (ex. 0FD9).",
                "Format invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (CmbProfile.SelectedItem is not ProfileOption opt)
            return;

        byte devClass = 0x00, ifaceClass = 0x03, subClass = 0x00, protocol = 0x00;
        if (opt.Profile == UsbDeviceProfile.VendorSpecific)
        {
            devClass = 0xFF;
            ifaceClass = 0xFF;
        }
        else if (opt.Profile == UsbDeviceProfile.Custom)
        {
            if (!TryParseHex8(TxtDevClass.Text, out devClass) ||
                !TryParseHex8(TxtIfaceClass.Text, out ifaceClass) ||
                !TryParseHex8(TxtSubClass.Text, out subClass) ||
                !TryParseHex8(TxtProtocol.Text, out protocol))
            {
                MessageBox.Show("Les codes de classe/protocole personnalis\u00E9s doivent \u00EAtre en hexad\u00E9cimal sur 2 chiffres (ex. FF).",
                    "Format invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        VirtualUsbDevice dev = new()
        {
            BusNum = 1,
            DevNum = _nextDevNum++,
            VendorId = vid,
            ProductId = pid,
            Manufacturer = string.IsNullOrWhiteSpace(TxtManufacturer.Text) ? "VirtualTech" : TxtManufacturer.Text.Trim(),
            Product = string.IsNullOrWhiteSpace(TxtProduct.Text) ? "USB Virtuel" : TxtProduct.Text.Trim(),
            SerialNumber = string.IsNullOrWhiteSpace(TxtSerial.Text) ? $"VT-{vid:X4}{pid:X4}" : TxtSerial.Text.Trim(),
            FirmwareVersion = string.IsNullOrWhiteSpace(TxtFirmware.Text) ? "1.03.000" : TxtFirmware.Text.Trim(),
            Profile = opt.Profile,
            StreamDeckPreset = opt.Preset,
            DeviceClass = devClass,
            InterfaceClass = ifaceClass,
            InterfaceSubClass = subClass,
            InterfaceProtocol = protocol
        };

        _devices.Add(dev);
        _server.RegisterDevice(dev);
        GridDevices.SelectedItem = dev;
        RefreshStreamDeckPanel();
        AppendLog($"Ajout\u00E9 : {dev.BusId} [VID:{dev.VidHex} PID:{dev.PidHex}] ({dev.ProfileLabel})");
    }

    private void BtnRemove_Click(object sender, RoutedEventArgs e)
    {
        if (GridDevices.SelectedItem is not VirtualUsbDevice dev)
            return;

        if (!_server.TryRemoveDevice(dev.BusId))
        {
            MessageBox.Show("D\u00E9tachez d'abord ce p\u00E9riph\u00E9rique avant de le supprimer.",
                "P\u00E9riph\u00E9rique actif", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _devices.Remove(dev);
        RefreshStreamDeckPanel();
        AppendLog($"Supprim\u00E9 : {dev.BusId}");
    }

    private async void BtnAttach_Click(object sender, RoutedEventArgs e)
    {
        if (GridDevices.SelectedItem is not VirtualUsbDevice dev)
        {
            MessageBox.Show("S\u00E9lectionnez un p\u00E9riph\u00E9rique dans la liste.", "S\u00E9lection requise", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!_server.IsRunning)
        {
            BtnToggleServer_Click(sender, e);
            if (!_server.IsRunning) return;
        }

        await RunUsbIpAsync($"attach -r 127.0.0.1 -b {dev.BusId}");
    }

    private async void BtnDetach_Click(object sender, RoutedEventArgs e)
    {
        if (GridDevices.SelectedItem is not VirtualUsbDevice dev)
        {
            MessageBox.Show("S\u00E9lectionnez un p\u00E9riph\u00E9rique dans la liste.", "S\u00E9lection requise", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        (int exitCode, string output) = await RunUsbIpAsync("port");
        if (exitCode != 0) return;

        string? portNumber = FindAttachedPort(output, dev.BusId);
        if (portNumber is null)
        {
            AppendLog($"Aucun port attach\u00E9 trouv\u00E9 pour {dev.BusId}. V\u00E9rifiez la sortie de 'usbip port'.");
            return;
        }

        await RunUsbIpAsync($"detach -p {portNumber}");
    }

    private void BtnOpenDevMgmt_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("devmgmt.msc") { UseShellExecute = true });
    }

    private async Task<(int ExitCode, string Output)> RunUsbIpAsync(string args)
    {
        string exe = TxtUsbIpPath.Text.Trim();
        AppendLog($"> {exe} {args}");

        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = exe,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using Process? proc = Process.Start(psi);
            if (proc is null)
                return (-1, string.Empty);

            string stdout = await proc.StandardOutput.ReadToEndAsync();
            string stderr = await proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync();

            string combined = $"{stdout}\n{stderr}".Trim();
            if (!string.IsNullOrEmpty(combined))
                AppendLog(combined);

            return (proc.ExitCode, combined);
        }
        catch (Exception ex)
        {
            AppendLog($"Erreur lors de l'ex\u00E9cution de usbip.exe : {ex.Message}");
            AppendLog("V\u00E9rifiez que usbip-win2 est install\u00E9 et que le chemin vers usbip.exe est correct.");
            return (-1, ex.Message);
        }
    }

    private static string? FindAttachedPort(string usbipPortOutput, string busId)
    {
        string? currentPort = null;
        foreach (string rawLine in usbipPortOutput.Split('\n'))
        {
            string line = rawLine.Trim();
            Match m = Regex.Match(line, @"^Port\s+(\d+):", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                currentPort = m.Groups[1].Value;
                continue;
            }

            if (currentPort is not null &&
                (line.Contains($"/{busId}", StringComparison.OrdinalIgnoreCase) ||
                 line.EndsWith($" {busId}", StringComparison.OrdinalIgnoreCase) ||
                 line.Equals(busId, StringComparison.OrdinalIgnoreCase)))
            {
                return currentPort;
            }
        }
        return null;
    }

    private static bool TryParseHex16(string text, out ushort value)
        => ushort.TryParse(text.Trim().Replace("0x", "", StringComparison.OrdinalIgnoreCase),
            NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);

    private static bool TryParseHex8(string text, out byte value)
        => byte.TryParse(text.Trim().Replace("0x", "", StringComparison.OrdinalIgnoreCase),
            NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);

    private void AppendLog(string message)
    {
        TxtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        TxtLog.ScrollToEnd();
    }
}