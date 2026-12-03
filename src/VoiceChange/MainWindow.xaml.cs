using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NAudio;
using NAudio.Wave;

namespace VoiceChange;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer meter = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(70) };
    private readonly VoiceCard[] cards;
    private LocalVoiceSession? session;
    private bool readingDevices;
    private bool devicesLoaded;

    public MainWindow()
    {
        InitializeComponent();
        var version = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        VersionLabel.Text = string.IsNullOrWhiteSpace(version) ? "" : $"v{version.Split('+')[0]}";
        var artwork = new BitmapImage(new Uri("pack://application:,,,/VoiceChange;component/Assets/portraits.jpg"));
        var width = artwork.PixelWidth / VoicePreset.BuiltIn.Length;
        var top = (int)(artwork.PixelHeight * 0.29);
        cards = VoicePreset.BuiltIn.Select((preset, index) =>
        {
            var portrait = new CroppedBitmap(artwork, new Int32Rect(index * width, top, width, artwork.PixelHeight - top));
            portrait.Freeze();
            return new VoiceCard(preset, portrait);
        }).ToArray();
        VoiceCards.ItemsSource = cards;
        meter.Tick += (_, _) => InputMeter.Value = Math.Min(1, (session?.InputPeak ?? 0) * 2.5);
        Loaded += LoadDevices;
        ShowReady();
    }

    private void LoadDevices(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadDevices;
        var settings = UserSettings.Read();
        OutputVolume.Value = double.IsFinite(settings.OutputVolume) ? Math.Clamp(settings.OutputVolume, 0, 1) : 0.3;
        RefreshDevices(settings.LocalInput, settings.LocalOutput);
        devicesLoaded = true;
    }

    private void RefreshDevices(string? microphone, string? destination)
    {
        readingDevices = true;
        try
        {
            var inputs = LocalVoiceSession.GetInputs();
            var outputs = LocalVoiceSession.GetOutputs();
            Microphone.ItemsSource = inputs;
            Destination.ItemsSource = outputs;
            Microphone.SelectedItem = inputs.FirstOrDefault(device => device.Label == microphone) ?? inputs.FirstOrDefault();
            Destination.SelectedItem = outputs.FirstOrDefault(device => device.Label == destination) ?? outputs.FirstOrDefault();
            if (inputs.Length == 0 || outputs.Length == 0)
            {
                ShowStatus("오디오 장치를 연결하세요", "Windows에서 마이크와 출력을 연결한 뒤 장치를 새로고침하세요.");
            }
            else
            {
                ShowReady();
            }
        }
        catch (MmException)
        {
            ShowStatus("장치 목록을 불러올 수 없습니다", "마이크와 출력을 다시 연결하고 장치를 새로고침하세요.");
        }
        finally
        {
            readingDevices = false;
        }
    }

    private void Voice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: VoiceCard card })
        {
            return;
        }
        if (session is not null)
        {
            session.SetPreset(card.Preset);
            ShowActive(card);
            return;
        }
        if (Microphone.SelectedItem is not LocalAudioDevice microphone || Destination.SelectedItem is not LocalAudioDevice destination)
        {
            ShowStatus("마이크와 출력을 선택하세요", "장치가 보이지 않으면 장치 새로고침을 눌러 주세요.");
            return;
        }

        var next = new LocalVoiceSession(microphone, destination, card.Preset);
        session = next;
        next.Stopped += Session_Stopped;
        next.SetVolume((float)OutputVolume.Value);
        try
        {
            next.Start();
            ShowActive(card);
            meter.Start();
        }
        catch (Exception ex) when (ex is MmException or InvalidOperationException)
        {
            StopLocal();
            ShowStatus("변조를 시작할 수 없습니다", "Windows의 마이크 접근 권한과 선택한 오디오 장치를 확인한 뒤 사진을 다시 눌러 주세요.");
        }
    }

    private void Session_Stopped(object? sender, StoppedEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (!ReferenceEquals(sender, session))
        {
            return;
        }
        StopLocal();
        ShowStatus("오디오 연결이 끊겼습니다", "마이크와 출력을 확인한 다음, 장치를 새로고침하고 사진을 다시 눌러 주세요.");
    });

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        StopLocal();
        RefreshDevices((Microphone.SelectedItem as LocalAudioDevice)?.Label, (Destination.SelectedItem as LocalAudioDevice)?.Label);
    }

    private void Device_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!devicesLoaded || readingDevices)
        {
            return;
        }
        if (session is not null)
        {
            StopLocal();
            ShowStatus("오디오 장치를 변경했습니다", "사진을 누르면 새 장치로 변조가 시작됩니다.");
        }
    }

    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => session?.SetVolume((float)e.NewValue);

    private void OpenAi_Click(object sender, RoutedEventArgs e)
    {
        StopLocal();
        ShowReady();
        new RvcWindow { Owner = this }.ShowDialog();
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => StopAndShowReady();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape && session is not null)
        {
            e.Handled = true;
            StopAndShowReady();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        StopLocal();
        if (devicesLoaded)
        {
            var settings = UserSettings.Read() with
            {
                LocalInput = (Microphone.SelectedItem as LocalAudioDevice)?.Label,
                LocalOutput = (Destination.SelectedItem as LocalAudioDevice)?.Label,
                OutputVolume = OutputVolume.Value
            };
            settings.TrySave();
        }
        base.OnClosed(e);
    }

    private void StopAndShowReady()
    {
        StopLocal();
        ShowReady();
    }

    private void StopLocal()
    {
        if (session is { } previous)
        {
            session = null;
            previous.Stopped -= Session_Stopped;
            try { previous.Dispose(); }
            catch (MmException) { }
        }
        meter.Stop();
        InputMeter.Value = 0;
        MeterPanel.Visibility = Visibility.Collapsed;
        StopButton.IsEnabled = false;
        foreach (var card in cards) card.IsActive = false;
    }

    private void ShowReady() => ShowStatus("사진을 눌러 시작하세요", "헤드폰을 출력으로 선택하면 변조된 목소리를 바로 들어볼 수 있습니다.");

    private void ShowActive(VoiceCard active)
    {
        foreach (var card in cards) card.IsActive = ReferenceEquals(card, active);
        MeterPanel.Visibility = Visibility.Visible;
        StopButton.IsEnabled = true;
        ShowStatus($"변조 중 · {active.Preset.Title}", "다른 사진을 눌러 목소리를 바꾸거나 Esc로 중지할 수 있습니다.");
    }

    private void ShowStatus(string title, string detail)
    {
        StatusTitle.Text = title;
        StatusDetail.Text = detail;
    }
}

internal sealed class VoiceCard(VoicePreset preset, ImageSource portrait) : INotifyPropertyChanged
{
    private bool active;

    public VoicePreset Preset { get; } = preset;
    public ImageSource Portrait { get; } = portrait;
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsActive
    {
        get => active;
        set
        {
            if (active == value) return;
            active = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsActive)));
        }
    }
}
