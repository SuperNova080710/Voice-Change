using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace VoiceChange;

public partial class RvcWindow : Window
{
    private static readonly AudioDevice MonitorOff = new(-1, "사용 안 함", "", 0);
    private static readonly Brush ConnectedColor = Brushes.SeaGreen;
    private static readonly Brush DisconnectedColor = Brushes.SlateGray;
    private static readonly Brush StartColor = new SolidColorBrush(Color.FromRgb(0xCB, 0xBE, 0xFF));
    private const string EngineDownloadUrl = "https://github.com/w-okada/voice-changer/blob/master/README_en.md";

    private readonly Func<int, EngineClient> createEngine;
    private readonly bool saveSettings;
    private string? characterName;
    private RvcModelLink? selectedLink;
    private CharacterPlayback? playback;
    private UserSettings settings;
    private CancellationTokenSource? engineWait;
    private Process? engineProcess;
    private EngineClient? engine;
    private EngineInfo? engineInfo;
    private bool busy;
    private bool refreshingSelections;
    private bool ownsAudio;
    private bool stopUnconfirmed;
    private bool closing;

    public RvcWindow() : this(port => new EngineClient(port), UserSettings.Read(), saveSettings: true)
    {
        Loaded += AutoConnect;
    }

    internal RvcWindow(Func<int, EngineClient> createEngine) : this(createEngine, new UserSettings(), saveSettings: false) { }

    internal RvcWindow(string name, RvcModelLink? link) : this()
    {
        characterName = name;
        selectedLink = link;
        Heading.Text = $"AI 음성 · {name}";
        UpdateControls();
    }

    internal RvcWindow(string name, RvcModelLink? link, string inputLabel, string outputLabel, bool cableMode, string? packagedModel = null) : this(name, link)
    {
        playback = new(inputLabel, outputLabel, cableMode, packagedModel);
        UpdateControls();
    }

    internal RvcModelLink? LinkedModel { get; private set; }
    private bool IsLinking => characterName is not null && playback is null;

    private RvcWindow(Func<int, EngineClient> createEngine, UserSettings settings, bool saveSettings)
    {
        this.createEngine = createEngine;
        this.settings = settings;
        this.saveSettings = saveSettings;
        InitializeComponent();
        Port.Text = (settings.Port is >= 1 and <= 65535 ? settings.Port : 18888).ToString(CultureInfo.InvariantCulture);
        var version = typeof(RvcWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        VersionLabel.Text = string.IsNullOrWhiteSpace(version) ? "" : $"v{version.Split('+')[0]}";
        SetOfflineStatus();
        UpdateControls();
    }

    private async void AutoConnect(object sender, RoutedEventArgs e)
    {
        Loaded -= AutoConnect;
        if (playback is not null && GetSavedLauncher() is { } launcher)
        {
            await ConnectOrLaunchAsync(launcher, automatic: true);
            return;
        }

        var connected = false;
        await RunAsync("실행 중인 VCClient 확인 중", async () =>
        {
            try
            {
                await ConnectAsync(GetPort());
                connected = true;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidDataException or JsonException)
            {
                SetOfflineStatus();
            }
        });
        if (connected) await StartCharacterAsync();
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        var startAfterConnect = engineInfo is null;
        var connected = false;
        await RunAsync("엔진 연결 중", async () =>
        {
            try
            {
                await ConnectAsync(GetPort());
                connected = true;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
            {
                engine?.Dispose();
                engine = null;
                ApplyInfo(null);
                SetupPanel.Visibility = Visibility.Visible;
                throw;
            }
        });
        if (connected && startAfterConnect) await StartCharacterAsync();
    }

    private async Task StartCharacterAsync()
    {
        if (playback is null || engine is null || engineInfo is not { AudioRequested: false }) return;
        if (selectedLink is null && playback.PackagedModel is { } path)
        {
            await RunAsync("캐릭터 AI 모델 준비 중", async () =>
            {
                var (info, link) = await engine.PreparePackagedModelAsync(path, characterName!);
                selectedLink = link;
                ApplyInfo(info);
                SetReadyStatus();
            });
        }

        if (ToggleButton.IsEnabled) await ToggleAsync();
    }

    private int GetPort()
    {
        if (int.TryParse(Port.Text, out var port) && port is >= 1 and <= 65535)
        {
            return port;
        }

        AdvancedSetup.IsExpanded = true;
        throw new InvalidDataException("HTTP 포트에 1부터 65535까지의 숫자를 입력해 주세요.");
    }

    private async Task ConnectAsync(int port, CancellationToken cancellation = default)
    {
        var next = createEngine(port);
        EngineInfo info;
        try
        {
            info = await next.GetInfoAsync(cancellation);
        }
        catch
        {
            next.Dispose();
            throw;
        }

        engine?.Dispose();
        engine = next;
        var keepSetupOpen = engineInfo is not null && SetupPanel.Visibility == Visibility.Visible;
        ApplyInfo(info);
        settings = settings with { Port = port };
        PersistSettings();
        if (!keepSetupOpen)
        {
            SetupPanel.Visibility = Visibility.Collapsed;
        }
        if (info.AudioRequested)
        {
            SetStatus("VCClient에서 이미 변조 중", "VCClient에서 먼저 중지한 뒤 연결 설정에서 장치를 새로고침하세요.");
        }
        else
        {
            SetReadyStatus();
        }
    }

    private void SetupToggle_Click(object sender, RoutedEventArgs e)
    {
        SetupPanel.Visibility = SetupPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        UpdateControls();
    }

    private void DownloadEngine_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(EngineDownloadUrl) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            SetStatus("VCClient 안내를 열 수 없습니다", "브라우저에서 w-okada/voice-changer GitHub 저장소를 열어 주세요.");
        }
    }

    private void ChooseEngine_Click(object sender, RoutedEventArgs e)
    {
        if (ChooseLauncher() is not null)
        {
            SetStatus("VCClient 실행 파일 선택됨", "VCClient 실행을 누르면 엔진이 시작됩니다.");
        }
    }

    private string? ChooseLauncher()
    {
        var dialog = new OpenFileDialog
        {
            Title = "VCClient 폴더의 start_http.bat 선택",
            Filter = "VCClient HTTP 실행 파일 (start_http.bat)|start_http.bat",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true)
        {
            return null;
        }

        if (!string.Equals(Path.GetFileName(dialog.FileName), "start_http.bat", StringComparison.OrdinalIgnoreCase)
            || dialog.FileName.StartsWith(@"\\", StringComparison.Ordinal))
        {
            SetStatus("실행 파일을 확인해 주세요", "이 PC에 압축을 푼 VCClient 폴더에서 start_http.bat을 선택하세요.");
            return null;
        }

        settings = settings with { EngineLauncher = dialog.FileName };
        PersistSettings();
        UpdateControls();
        return dialog.FileName;
    }

    private string? GetSavedLauncher()
    {
        var launcher = settings.EngineLauncher;
        return !string.IsNullOrWhiteSpace(launcher) && Path.IsPathFullyQualified(launcher) && File.Exists(launcher)
            && string.Equals(Path.GetFileName(launcher), "start_http.bat", StringComparison.OrdinalIgnoreCase)
            && !launcher.StartsWith(@"\\", StringComparison.Ordinal) ? launcher : null;
    }

    private async void LaunchEngine_Click(object sender, RoutedEventArgs e)
    {
        if ((GetSavedLauncher() ?? ChooseLauncher()) is { } launcher) await ConnectOrLaunchAsync(launcher);
    }

    private async Task ConnectOrLaunchAsync(string launcher, bool automatic = false)
    {
        var connected = false;
        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(36));
        engineWait = wait;
        await RunAsync("VCClient 시작 대기 중", async () =>
        {
            var port = GetPort();
            try
            {
                try
                {
                    await ConnectAsync(port, wait.Token);
                    connected = true;
                    return;
                }
                catch (HttpRequestException) { }
                catch (OperationCanceledException) when (!wait.IsCancellationRequested) { }

                if (engineProcess is null || engineProcess.HasExited)
                {
                    engineProcess?.Dispose();
                    engineProcess = Process.Start(new ProcessStartInfo(launcher)
                    {
                        WorkingDirectory = Path.GetDirectoryName(launcher)!,
                        UseShellExecute = true,
                        WindowStyle = automatic ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Minimized
                    });
                }

                while (true)
                {
                    try
                    {
                        await Task.Delay(850, wait.Token);
                        await ConnectAsync(port, wait.Token);
                        connected = true;
                        break;
                    }
                    catch (HttpRequestException) when (!wait.IsCancellationRequested) { }
                    catch (OperationCanceledException) when (!wait.IsCancellationRequested) { }
                }
            }
            catch (OperationCanceledException) when (wait.IsCancellationRequested)
            {
                SetStatus("연결 대기 종료", "VCClient가 준비되면 연결 확인을 눌러 주세요. 최초 실행은 더 오래 걸릴 수 있습니다.");
            }
            catch (Win32Exception)
            {
                SetStatus("VCClient를 실행할 수 없습니다", "압축이 모두 풀렸는지 확인한 뒤 실행 파일을 다시 선택해 주세요.");
            }
        });
        engineWait = null;
        UpdateControls();
        if (connected) await StartCharacterAsync();
    }

    private void CancelWait_Click(object sender, RoutedEventArgs e) => engineWait?.Cancel();

    private void PersistSettings()
    {
        if (saveSettings)
        {
            settings.TrySave();
        }
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (engine is null || engineInfo?.FreeSlots.FirstOrDefault(-1) is not >= 0)
        {
            return;
        }

        var dialog = new OpenFileDialog { Title = "RVC 모델 추가", Filter = "RVC ONNX 모델 (*.onnx)|*.onnx", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        await RunAsync("모델 추가 중", async () =>
        {
            var info = await engine.GetInfoAsync();
            ApplyInfo(info);
            var slot = info.FreeSlots.FirstOrDefault(-1);
            if (info.AudioRequested || slot < 0)
            {
                throw new InvalidDataException("변조를 중지하고 VCClient에 빈 슬롯이 있는지 확인해 주세요.");
            }

            ApplyInfo(await engine.ImportModelAsync(dialog.FileName, slot), slot);
            SetReadyStatus();
        });
    }

    private async void Toggle_Click(object sender, RoutedEventArgs e) => await ToggleAsync();

    protected override async void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && ToggleButton.IsEnabled)
        {
            e.Handled = true;
            if (!e.IsRepeat)
            {
                await ToggleAsync();
            }
        }
    }

    private async Task ToggleAsync()
    {
        if (busy)
        {
            return;
        }

        if (IsLinking && engineInfo is { AudioRequested: false } && Characters.SelectedItem is ModelSlot linked)
        {
            LinkedModel = new(linked.SlotIndex, linked.ModelFile);
            DialogResult = true;
            return;
        }

        if (ownsAudio)
        {
            await RunAsync("변조 중지 중", async () =>
            {
                await StopOwnedAudioAsync();
                SetReadyStatus();
            });
            return;
        }

        if (engine is null || Characters.SelectedItem is not ModelSlot model
            || InputDevice.SelectedItem is not AudioDevice input || OutputDevice.SelectedItem is not AudioDevice output)
        {
            return;
        }

        var monitor = MonitorDevice.SelectedItem as AudioDevice;
        if (monitor?.Index == output.Index)
        {
            SetStatus("오디오 장치를 확인해 주세요", "별도 미리 듣기를 끄거나 출력과 다른 장치를 선택해 주세요.");
            return;
        }

        await RunAsync("변조 준비 중", async () =>
        {
            var info = await engine.GetInfoAsync();
            if (info.AudioRequested)
            {
                ApplyInfo(info);
                throw new InvalidDataException("VCClient에서 기존 변조를 중지한 뒤 새로고침을 눌러 주세요.");
            }

            if (playback is not null && !info.Models.Any(candidate => selectedLink!.Matches(candidate)))
            {
                ApplyInfo(info);
                throw new InvalidDataException(playback.PackagedModel is not null
                    ? "동봉 모델의 등록 정보가 바뀌었습니다. 창을 닫고 캐릭터를 다시 선택하세요."
                    : "연결했던 모델이 바뀌었습니다. 캐릭터 음성 설정에서 모델을 다시 연결하세요.");
            }

            await engine.SetModelAsync(model.SlotIndex);
            await engine.ConfigureAudioAsync(input, output, monitor);
            await StartOwnedAudioAsync();
            SetActiveStatus(model);
        });
    }

    private async void Character_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (refreshingSelections || busy)
        {
            return;
        }
        if (engine is not null && ownsAudio && Characters.SelectedItem is ModelSlot model)
        {
            await RunAsync("캐릭터 전환 중", async () =>
            {
                await StopOwnedAudioAsync();
                await engine.SetModelAsync(model.SlotIndex);
                await StartOwnedAudioAsync();
                SetActiveStatus(model);
            });
        }
        else if (engineInfo is { AudioRequested: false })
        {
            SetReadyStatus();
        }
        UpdateControls();
    }

    private void Device_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!refreshingSelections && !busy && StatusTitle is not null)
        {
            if (engineInfo is { AudioRequested: false } && !ownsAudio)
            {
                SetReadyStatus();
            }
            UpdateControls();
        }
    }

    private void ApplyInfo(EngineInfo? info, int? selectSlot = null)
    {
        var lastSlot = (Characters.SelectedItem as ModelSlot)?.SlotIndex;
        var lastInput = (InputDevice.SelectedItem as AudioDevice)?.Index;
        var lastOutput = (OutputDevice.SelectedItem as AudioDevice)?.Index;
        var lastMonitor = (MonitorDevice.SelectedItem as AudioDevice)?.Index;

        engineInfo = info;
        refreshingSelections = true;
        try
        {
            Characters.ItemsSource = info?.Models;
            var linked = selectedLink is null ? null : info?.Models.FirstOrDefault(selectedLink.Matches);
            Characters.SelectedItem = playback is not null ? linked
                : info?.Models.FirstOrDefault(model => model.SlotIndex == (selectSlot ?? lastSlot))
                    ?? linked ?? info?.Models.FirstOrDefault(model => model.SlotIndex == info.SelectedSlot)
                    ?? info?.Models.FirstOrDefault();

            var inputs = info?.InputDevices ?? [];
            var outputs = info?.OutputDevices ?? [];
            if (playback is { } route)
            {
                inputs = inputs.Where(device => !AudioRouting.IsCableReceiver(device.Name)).ToArray();
                outputs = outputs.Where(device => (AudioRouting.GetCableReceiver(device.Name) is not null) == route.CableMode).ToArray();
            }
            InputDevice.ItemsSource = inputs;
            OutputDevice.ItemsSource = outputs;
            InputDevice.SelectedItem = playback is null
                ? inputs.FirstOrDefault(device => device.Index == (lastInput ?? info?.InputId))
                : FindEndpoint(inputs, playback.InputLabel);
            OutputDevice.SelectedItem = playback is null
                ? outputs.FirstOrDefault(device => device.Index == (lastOutput ?? info?.OutputId))
                : FindEndpoint(outputs, playback.OutputLabel);

            AudioDevice[] monitors = info is null ? [] : playback is null ? [MonitorOff, .. info.OutputDevices] : [MonitorOff];
            MonitorDevice.ItemsSource = monitors;
            MonitorDevice.SelectedItem = monitors.FirstOrDefault(device => device.Index == (lastMonitor ?? info?.MonitorId)) ?? monitors.FirstOrDefault();
        }
        finally
        {
            refreshingSelections = false;
        }
    }

    private static AudioDevice? FindEndpoint(AudioDevice[] devices, string label)
    {
        var matches = devices.Where(device => string.Equals(device.Name, label, StringComparison.OrdinalIgnoreCase)
            || (label.Length == 31 && device.Name.StartsWith(label, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (matches.Select(device => device.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1) return matches[0];

        var cable = AudioRouting.GetCableReceiver(label);
        return cable is null ? null : devices.FirstOrDefault(device => AudioRouting.GetCableReceiver(device.Name) == cable);
    }

    private async Task StartOwnedAudioAsync()
    {
        // A timed-out request may still reach VCClient. Keep Stop available until the engine confirms it.
        ownsAudio = true;
        stopUnconfirmed = true;
        await engine!.SetRunningAsync(true);
        stopUnconfirmed = false;
    }

    private async Task StopOwnedAudioAsync()
    {
        stopUnconfirmed = true;
        await engine!.SetRunningAsync(false);
        ownsAudio = false;
        stopUnconfirmed = false;
    }

    private async Task RunAsync(string action, Func<Task> work)
    {
        busy = true;
        SetStatus(action, "");
        UpdateControls();
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            if (stopUnconfirmed)
            {
                SetStatus("오디오 상태 확인 필요", "변조 중지를 다시 눌러 주세요. 엔진 연결이 끊겼다면 VCClient에서 직접 중지해 주세요.");
            }
            else
            {
                var detail = ex switch
                {
                    HttpRequestException or OperationCanceledException => "VCClient v2가 HTTP 모드로 실행 중인지, 포트가 맞는지 확인해 주세요.",
                    InvalidDataException => ex.Message,
                    UnauthorizedAccessException or IOException => "모델 파일을 읽지 못했습니다. 파일 위치와 접근 권한을 확인해 주세요.",
                    _ => "VCClient 콘솔과 앱에 선택한 모델 및 장치를 확인해 주세요."
                };
                SetStatus("요청을 완료하지 못했습니다", detail);
            }
        }
        finally
        {
            busy = false;
            UpdateControls();
        }
    }

    private void SetOfflineStatus() => SetStatus("VCClient 연결이 필요합니다", "VCClient를 실행하면 캐릭터와 오디오 장치를 선택할 수 있습니다.");

    private void SetReadyStatus()
    {
        if (IsLinking && Characters.SelectedItem is ModelSlot)
        {
            SetStatus($"{characterName}에 사용할 모델을 선택하세요", "목록에서 모델을 고른 뒤 ‘이 모델 연결’을 누르세요.");
            return;
        }
        if (playback is not null && Characters.SelectedItem is null)
        {
            if (playback.PackagedModel is not null && selectedLink is null)
                SetStatus("캐릭터 AI 모델 준비 중", "동봉된 모델을 불러옵니다.");
            else
                SetStatus("연결했던 AI 모델을 찾을 수 없습니다", "창을 닫고 캐릭터 음성 설정에서 모델을 다시 연결하세요.");
            return;
        }
        if (engineInfo?.Models.Length is not > 0)
        {
            SetStatus("캐릭터 모델을 추가하세요", "모델 추가에서 원하는 캐릭터의 RVC ONNX 파일을 선택하세요.");
        }
        else if (InputDevice.SelectedItem is not AudioDevice || OutputDevice.SelectedItem is not AudioDevice)
        {
            SetStatus("오디오 장치를 선택하세요", "마이크와 변조 음성을 들을 헤드폰을 선택하세요.");
        }
        else if (HasDuplicateOutput())
        {
            SetStatus("출력 장치가 겹칩니다", "별도 미리 듣기를 끄거나 다른 장치를 선택하세요.");
        }
        else
        {
            SetStatus("변조 준비 완료", "변조 시작을 누르거나 Ctrl + Enter를 누르세요.");
        }
    }

    private bool HasDuplicateOutput() => OutputDevice.SelectedItem is AudioDevice output
        && MonitorDevice.SelectedItem is AudioDevice monitor && monitor.Index == output.Index;

    private void SetActiveStatus(ModelSlot model) => SetStatus($"변조 켜짐 · {characterName ?? model.Label}",
        "말해 보세요. 목록에서 캐릭터를 바꾸거나 Ctrl + Enter로 중지할 수 있습니다.");

    private void SetStatus(string title, string detail)
    {
        StatusTitle.Text = title;
        StatusDetail.Text = detail;
    }

    private void UpdateControls()
    {
        var connected = engineInfo is not null;
        var externalAudio = !ownsAudio && engineInfo?.AudioRequested == true;
        var canConfigure = connected && !busy && !ownsAudio && !externalAudio;
        EngineDot.Fill = connected ? ConnectedColor : DisconnectedColor;
        EngineState.Text = connected ? "엔진 연결됨" : "엔진 연결 안 됨";
        SetupToggle.Content = SetupPanel.Visibility == Visibility.Visible ? "설정 접기" : "연결 설정";
        SetupToggle.IsEnabled = !busy;
        SetupHint.Text = connected ? "포트를 변경하거나 장치 목록을 다시 불러올 수 있습니다."
            : "VCClient를 처음 사용한다면 패키지를 받아 압축을 푼 뒤, 실행 버튼에서 start_http.bat을 선택하세요.";
        Port.IsEnabled = !busy && !ownsAudio;
        ConnectButton.IsEnabled = Port.IsEnabled;
        ConnectButton.Content = connected ? "장치 새로고침" : "연결 확인";
        DownloadEngine.IsEnabled = LaunchEngine.IsEnabled = ChooseEngine.IsEnabled = Port.IsEnabled;
        CancelWait.Visibility = busy && engineWait is not null ? Visibility.Visible : Visibility.Collapsed;
        BusyProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        ImportButton.IsEnabled = playback is null && canConfigure && engineInfo!.FreeSlots.Length > 0;
        Characters.IsEnabled = playback is null && connected && !busy && !externalAudio && !stopUnconfirmed;
        InputDevice.IsEnabled = OutputDevice.IsEnabled = MonitorDevice.IsEnabled = canConfigure;
        ModelCount.Text = connected ? $"등록된 캐릭터 {Characters.Items.Count}개" : "RVC 음성 모델";
        EmptyModelTitle.Text = connected ? "아직 캐릭터가 없습니다" : "엔진에 연결해 주세요";
        EmptyModels.Text = connected ? "모델 추가에서 사용할 캐릭터의 ONNX 파일을 선택하세요."
            : "VCClient에 연결하면 등록된 캐릭터를 여기에서 고를 수 있습니다.";
        EmptyModelPanel.Visibility = Characters.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Characters.Visibility = Characters.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        AudioGuide.Text = !connected ? "엔진에 연결하면 이 PC의 마이크와 출력 장치가 표시됩니다."
            : HasDuplicateOutput() ? "출력과 별도 미리 듣기에 서로 다른 장치를 선택하세요."
            : playback is { CableMode: true } ? "디스코드의 입력에서 연결된 가상 케이블의 Output 장치를 선택하세요."
            : "출력을 헤드폰으로 설정하면 변조된 음성을 바로 들을 수 있습니다.";
        ToggleButton.Content = IsLinking ? "이 모델 연결" : ownsAudio ? "변조 중지" : "변조 시작";
        ToggleButton.Background = ownsAudio ? Brushes.MistyRose : StartColor;
        var canPlay = InputDevice.SelectedItem is AudioDevice && OutputDevice.SelectedItem is AudioDevice && !HasDuplicateOutput();
        ToggleButton.IsEnabled = !busy && (ownsAudio || (canConfigure && Characters.SelectedItem is ModelSlot && (IsLinking || canPlay)));
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || closing)
        {
            return;
        }

        if (busy || ownsAudio)
        {
            e.Cancel = true;
            if (busy)
            {
                engineWait?.Cancel();
                return;
            }

            await RunAsync("오디오 연결 종료 중", StopOwnedAudioAsync);
            if (!ownsAudio || MessageBox.Show(this,
                "앱에서 변조가 중지됐는지 확인할 수 없습니다. 창을 닫은 뒤 VCClient에서 오디오를 중지해 주세요. 창을 닫을까요?",
                "오디오 상태 확인 필요", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            {
                closing = true;
                _ = Dispatcher.BeginInvoke(new Action(Close));
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        engine?.Dispose();
        engineProcess?.Dispose();
        base.OnClosed(e);
    }

    private sealed record CharacterPlayback(string InputLabel, string OutputLabel, bool CableMode, string? PackagedModel);
}
