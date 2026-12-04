using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using NAudio;
using NAudio.Wave;

namespace VoiceChange;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer meter = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(70) };
    private readonly VoiceCard[] cards;
    private readonly ICollectionView voices;
    private LocalVoiceSession? session;
    private WaveOut? previewPlayer;
    private AudioFileReader? previewAudio;
    private VoiceCard? previewCard;
    private LocalAudioDevice[] availableOutputs = [];
    private string? previewDestination;
    private string? cableDestination;
    private bool canStartVoice;
    private bool readingDevices;
    private bool devicesLoaded;

    private bool IsCableMode => CableMode.IsChecked == true;

    public MainWindow()
    {
        InitializeComponent();
        var version = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        VersionLabel.Text = string.IsNullOrWhiteSpace(version) ? "" : $"v{version.Split('+')[0]}";
        var portraits = VoicePreset.BuiltIn.Select(preset => preset.PortraitAsset).Distinct().ToDictionary(
            asset => asset, asset => new BitmapImage(new Uri($"pack://application:,,,/VoiceChange;component/Assets/{asset}")));
        cards = VoicePreset.BuiltIn.Select(preset =>
        {
            var artwork = portraits[preset.PortraitAsset];
            return new VoiceCard(preset, preset.PortraitTile is int index ? CropPortrait(artwork, index) : artwork);
        }).ToArray();
        voices = CollectionViewSource.GetDefaultView(cards);
        voices.Filter = item =>
        {
            var selected = (VoiceCategories.SelectedItem as CategoryOption)?.Category;
            return item is VoiceCard card && (selected is null || card.Preset.Category == selected);
        };
        VoiceCards.ItemsSource = voices;
        VoiceCategories.ItemsSource = new[]
        {
            new CategoryOption("전체", null), new CategoryOption("남성", VoiceCategory.Male),
            new CategoryOption("여성", VoiceCategory.Female), new CategoryOption("로봇", VoiceCategory.Robot),
            new CategoryOption("판타지", VoiceCategory.Fantasy)
        };
        VoiceCategories.SelectedIndex = 0;
        meter.Tick += (_, _) => InputMeter.Value = Math.Min(1, (session?.InputPeak ?? 0) * 2.5);
        Loaded += LoadDevices;
        ShowStatus("오디오 장치를 확인 중입니다", "마이크와 출력을 불러오면 사진을 눌러 시작할 수 있습니다.");
    }

    private static CroppedBitmap CropPortrait(BitmapSource artwork, int index)
    {
        const int columns = 4;
        const int rows = 2;
        var width = artwork.PixelWidth / columns;
        var height = artwork.PixelHeight / rows;
        var size = Math.Min(width, height);
        var x = index % columns * width + (width - size) / 2;
        var y = index / columns * height + (height - size) / 4;
        var portrait = new CroppedBitmap(artwork, new Int32Rect(x, y, size, size));
        portrait.Freeze();
        return portrait;
    }

    private void Category_Changed(object sender, SelectionChangedEventArgs e) => voices.Refresh();

    private void LoadDevices(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadDevices;
        var settings = UserSettings.Read();
        foreach (var card in cards)
        {
            card.Configuration = settings.CharacterVoices?.GetValueOrDefault(card.Preset.Id) ?? new();
        }
        previewDestination = settings.LocalOutput;
        cableDestination = settings.LocalCableOutput;
        if (previewDestination is not null && AudioRouting.GetCableReceiver(previewDestination) is not null)
        {
            cableDestination ??= previewDestination;
            previewDestination = null;
        }
        OutputVolume.Value = double.IsFinite(settings.OutputVolume) ? Math.Clamp(settings.OutputVolume, 0, 1) : 0.3;
        devicesLoaded = true;
        RefreshDevices(settings.LocalInput);
    }

    private void RefreshDevices(string? microphone)
    {
        readingDevices = true;
        try
        {
            var inputs = AudioRouting.GetMicrophones(LocalVoiceSession.GetInputs());
            availableOutputs = LocalVoiceSession.GetOutputs();
            Microphone.ItemsSource = inputs;
            Microphone.SelectedItem = inputs.FirstOrDefault(device => device.Label == microphone) ?? inputs.FirstOrDefault();
            RefreshDestinations();
            ShowReady();
        }
        catch (MmException)
        {
            Microphone.ItemsSource = null;
            availableOutputs = [];
            RefreshDestinations();
            UpdateModeGuide();
            ShowStatus("장치 목록을 불러올 수 없습니다", "마이크와 출력을 다시 연결하고 장치를 새로고침하세요.");
        }
        finally
        {
            readingDevices = false;
        }
    }

    private void RefreshDestinations()
    {
        var cableMode = IsCableMode;
        var destinations = AudioRouting.GetDestinations(availableOutputs, cableMode);
        var destination = AudioRouting.PickDestination(destinations, cableMode ? cableDestination : previewDestination, cableMode);
        Destination.ItemsSource = destinations;
        Destination.SelectedItem = destination;
        Destination.IsEnabled = destinations.Length > 0;
    }

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (!devicesLoaded) return;

        StopPreview();
        StopLocal();
        readingDevices = true;
        try { RefreshDestinations(); }
        finally { readingDevices = false; }
        ShowReady();
    }

    private void OpenCableDownload_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://vb-audio.com/Cable/") { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception)
        {
            ShowStatus("다운로드 페이지를 열 수 없습니다", "브라우저에서 vb-audio.com/Cable/을 열어 주세요.");
        }
    }

    private void Voice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: VoiceCard card })
        {
            return;
        }
        StopPreview();
        if (Microphone.SelectedItem is not LocalAudioDevice microphone || Destination.SelectedItem is not LocalAudioDevice destination)
        {
            ShowStatus("마이크와 출력을 선택하세요", "장치가 보이지 않으면 장치 새로고침을 눌러 주세요.");
            return;
        }

        var model = card.Configuration.Model;
        var packagedModel = model is null ? card.PackagedModel : null;
        if (model is not null || packagedModel is not null)
        {
            StopLocal();
            ShowReady();
            new RvcWindow(card.Preset.Title, model, microphone.Label, destination.Label, IsCableMode, packagedModel) { Owner = this }.ShowDialog();
            return;
        }

        if (session is not null)
        {
            session.SetPreset(card.Preset);
            ShowActive(card);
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

    private void VoiceOptions_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        }
    }

    private void ChoosePreview_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: VoiceCard card }) ChoosePreview(card);
    }

    private void ChoosePreview(VoiceCard card)
    {
        var dialog = new OpenFileDialog
        {
            Title = $"{card.Preset.Title} 미리 듣기 파일 선택",
            Filter = "음성 샘플 (*.mp3;*.wav)|*.mp3;*.wav",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true)
        {
            SaveCharacter(card, card.Configuration with { PreviewPath = dialog.FileName });
        }
    }

    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: VoiceCard card }) return;
        if (ReferenceEquals(card, previewCard))
        {
            StopPreview();
            ShowReady();
            return;
        }

        var destinations = AudioRouting.GetDestinations(availableOutputs, cableMode: false);
        if (AudioRouting.PickDestination(destinations, previewDestination, cableMode: false) is not { } output)
        {
            ShowStatus("미리 듣기 출력을 찾지 못했습니다", "헤드폰을 연결하고 장치를 새로고침하세요.");
            return;
        }
        string? path = card.Configuration.PreviewPath ?? Path.Combine(AppContext.BaseDirectory, "Samples", $"{card.Preset.Id}.mp3");
        if (!File.Exists(path))
        {
            ChoosePreview(card);
            path = card.Configuration.PreviewPath;
            if (!File.Exists(path)) return;
        }

        StopPreview();
        StopLocal();
        try
        {
            previewAudio = new AudioFileReader(path!) { Volume = (float)OutputVolume.Value };
            previewPlayer = new WaveOut { DeviceNumber = output.Number };
            previewPlayer.PlaybackStopped += Preview_Stopped;
            previewPlayer.Init(previewAudio.ToWaveProvider16());
            previewCard = card;
            previewPlayer.Play();
            ShowStatus($"샘플 재생 중 · {card.Preset.Title}", "같은 ▶ 버튼이나 Esc를 누르면 중지합니다.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MmException
            or InvalidOperationException or FormatException or COMException or ArgumentException or NotSupportedException)
        {
            StopPreview();
            ShowStatus("샘플을 재생할 수 없습니다", "캐릭터 음성 설정에서 다른 MP3 또는 WAV 파일을 선택하세요.");
        }
    }

    private void Preview_Stopped(object? sender, StoppedEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (!ReferenceEquals(sender, previewPlayer)) return;
        StopPreview();
        if (e.Exception is null) ShowReady();
        else ShowStatus("미리 듣기 연결이 끊겼습니다", "헤드폰을 연결하고 장치를 새로고침하세요.");
    });

    private void StopPreview()
    {
        var player = previewPlayer;
        previewPlayer = null;
        previewCard = null;
        try
        {
            if (player is not null)
            {
                player.PlaybackStopped -= Preview_Stopped;
                player.Dispose();
            }
        }
        catch (MmException) { }
        finally
        {
            previewAudio?.Dispose();
            previewAudio = null;
        }
    }

    private void LinkModel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { DataContext: VoiceCard card }) return;
        StopPreview();
        StopLocal();
        ShowReady();
        var dialog = new RvcWindow(card.Preset.Title, card.Configuration.Model) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.LinkedModel is { } model)
        {
            SaveCharacter(card, card.Configuration with { Model = model });
        }
    }

    private void UnlinkModel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: VoiceCard card })
        {
            SaveCharacter(card, card.Configuration with { Model = null });
        }
    }

    private void SaveCharacter(VoiceCard card, CharacterVoiceSettings configuration)
    {
        var settings = UserSettings.Read();
        var voices = settings.CharacterVoices ?? new();
        voices[card.Preset.Id] = configuration;
        if (!(settings with { CharacterVoices = voices }).TrySave())
        {
            ShowStatus("캐릭터 설정을 저장하지 못했습니다", "Windows 사용자 설정 폴더에 쓸 수 있는지 확인하세요.");
            return;
        }

        card.Configuration = configuration;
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
        StopPreview();
        StopLocal();
        RefreshDevices((Microphone.SelectedItem as LocalAudioDevice)?.Label);
    }

    private void Device_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!devicesLoaded || readingDevices)
        {
            return;
        }
        if (ReferenceEquals(sender, Destination) && Destination.SelectedItem is LocalAudioDevice destination)
        {
            if (IsCableMode) cableDestination = destination.Label;
            else previewDestination = destination.Label;
        }
        StopPreview();
        var wasRunning = session is not null;
        if (session is not null)
        {
            StopLocal();
        }
        ShowReady();
        if (wasRunning && canStartVoice)
        {
            ShowStatus("오디오 장치를 변경했습니다", "사진을 누르면 새 장치로 변조가 시작됩니다.");
        }
    }

    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        session?.SetVolume((float)e.NewValue);
        if (previewAudio is not null) previewAudio.Volume = (float)e.NewValue;
    }

    private void OpenAi_Click(object sender, RoutedEventArgs e)
    {
        StopPreview();
        StopLocal();
        ShowReady();
        new RvcWindow { Owner = this }.ShowDialog();
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => StopAndShowReady();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape && (session is not null || previewPlayer is not null))
        {
            e.Handled = true;
            StopAndShowReady();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        StopPreview();
        StopLocal();
        if (devicesLoaded)
        {
            var settings = UserSettings.Read() with
            {
                LocalInput = (Microphone.SelectedItem as LocalAudioDevice)?.Label,
                LocalOutput = previewDestination,
                LocalCableOutput = cableDestination,
                OutputVolume = OutputVolume.Value
            };
            settings.TrySave();
        }
        base.OnClosed(e);
    }

    private void StopAndShowReady()
    {
        StopPreview();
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

    private string? UpdateModeGuide()
    {
        var cableMode = IsCableMode;
        var destination = Destination.SelectedItem as LocalAudioDevice;
        var receiver = cableMode && destination is not null ? AudioRouting.GetCableReceiver(destination.Label) : null;
        CableGuide.Visibility = cableMode ? Visibility.Visible : Visibility.Collapsed;
        DestinationLabel.Content = cableMode ? "Voice Change 출력 (가상 케이블)" : "헤드폰 출력";
        canStartVoice = Microphone.SelectedItem is LocalAudioDevice && destination is not null
            && (!cableMode || receiver is not null);
        foreach (var card in cards) card.CanStart = canStartVoice;

        if (cableMode)
        {
            GetCableButton.Visibility = receiver is null ? Visibility.Visible : Visibility.Collapsed;
            CableGuideTitle.Text = receiver is null ? "가상 오디오 케이블을 연결하세요" : "가상 케이블을 찾았습니다";
            CableOutputStep.Text = receiver is null
                ? "VB-CABLE을 설치하고 Windows를 다시 시작한 뒤 ‘장치 다시 찾기’를 누르세요."
                : "Voice Change 출력에 가상 케이블을 선택했습니다. 케이블이 여러 개면 아래에서 바꿀 수 있습니다.";
            CableInputStep.Text = $"디스코드 사용자 설정 → 음성 및 비디오 → 입력 장치에서 ‘{receiver ?? "CABLE Output"}’을 선택하세요. 게임에서도 같은 입력 장치를 고르세요.";
        }
        return receiver;
    }

    private void ShowReady()
    {
        var receiver = UpdateModeGuide();
        if (IsCableMode && receiver is null)
        {
            ShowStatus("가상 케이블 설정이 필요합니다", "위의 연결 안내를 따라 장치를 설정하면 사진을 누를 수 있습니다.");
        }
        else if (!canStartVoice)
        {
            ShowStatus("오디오 장치를 연결하세요", "Windows에서 마이크와 출력을 연결한 뒤 장치를 새로고침하세요.");
        }
        else if (IsCableMode)
        {
            ShowStatus("사진을 눌러 시작하세요", $"디스코드·게임에서 마이크를 ‘{receiver}’으로 선택하세요.");
        }
        else
        {
            ShowStatus("사진을 눌러 시작하세요", "변조된 목소리를 선택한 헤드폰에서 들을 수 있습니다.");
        }
    }

    private void ShowActive(VoiceCard active)
    {
        foreach (var card in cards) card.IsActive = ReferenceEquals(card, active);
        MeterPanel.Visibility = Visibility.Visible;
        StopButton.IsEnabled = true;
        ShowStatus($"변조 중 · {active.Preset.Title}", IsCableMode
            ? "변조된 음성을 가상 케이블로 보내고 있습니다. Esc로 중지할 수 있습니다."
            : "다른 사진을 눌러 목소리를 바꾸거나 Esc로 중지할 수 있습니다.");
    }

    private void ShowStatus(string title, string detail)
    {
        StatusTitle.Text = title;
        StatusDetail.Text = detail;
    }

    private sealed record CategoryOption(string Label, VoiceCategory? Category);
}

internal sealed class VoiceCard(VoicePreset preset, ImageSource portrait) : INotifyPropertyChanged
{
    private bool active;
    private bool canStart;
    private CharacterVoiceSettings configuration = new();

    public VoicePreset Preset { get; } = preset;
    public ImageSource Portrait { get; } = portrait;
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool HasManualModel => Configuration.Model is not null;
    public bool HasModel => HasManualModel || PackagedModel is not null;
    public string? PackagedModel
    {
        get
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Models", $"{Preset.Id}.onnx");
            return File.Exists(path) ? path : null;
        }
    }

    public CharacterVoiceSettings Configuration
    {
        get => configuration;
        set
        {
            configuration = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasManualModel)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasModel)));
        }
    }

    public bool CanStart
    {
        get => canStart;
        set
        {
            if (canStart == value) return;
            canStart = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanStart)));
        }
    }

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
