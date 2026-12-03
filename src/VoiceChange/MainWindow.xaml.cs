using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace VoiceChange;

public partial class MainWindow : Window
{
    private static readonly AudioDevice MonitorOff = new(-1, "사용 안 함", "", 0);

    private readonly Func<int, EngineClient> createEngine;
    private EngineClient? engine;
    private EngineInfo? engineInfo;
    private bool busy;
    private bool refreshingSelections;
    private bool ownsAudio;
    private bool stopUnconfirmed;
    private bool closing;

    public MainWindow() : this(port => new EngineClient(port)) { }

    internal MainWindow(Func<int, EngineClient> createEngine)
    {
        this.createEngine = createEngine;
        InitializeComponent();
        SetStatus("엔진 연결 대기 중", "VCClient v2를 실행한 다음 엔진 연결을 눌러 주세요.");
        UpdateControls();
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(Port.Text, out var port) || port is < 1 or > 65535)
        {
            SetStatus("포트를 확인해 주세요", "1부터 65535까지의 포트 번호를 입력하세요.");
            return;
        }

        await RunAsync("엔진 연결 중", async () =>
        {
            var next = createEngine(port);
            EngineInfo info;
            try
            {
                info = await next.GetInfoAsync();
            }
            catch
            {
                next.Dispose();
                engine?.Dispose();
                engine = null;
                ApplyInfo(null);
                throw;
            }

            engine?.Dispose();
            engine = next;
            ApplyInfo(info);
            if (info.AudioRequested)
            {
                SetStatus("VCClient에서 오디오 사용 중", "VCClient에서 기존 변조를 중지한 다음 이 앱에서 새로고침을 눌러 주세요.");
            }
            else
            {
                SetReadyStatus();
            }
        });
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

    private async void Toggle_Click(object sender, RoutedEventArgs e)
    {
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
        UpdateControls();
    }

    private void Device_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!refreshingSelections && !busy && StatusTitle is not null)
        {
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
            Characters.SelectedItem = info?.Models.FirstOrDefault(model => model.SlotIndex == (selectSlot ?? lastSlot ?? info.SelectedSlot))
                ?? info?.Models.FirstOrDefault();
            InputDevice.ItemsSource = info?.InputDevices;
            InputDevice.SelectedItem = info?.InputDevices.FirstOrDefault(device => device.Index == (lastInput ?? info.InputId));
            OutputDevice.ItemsSource = info?.OutputDevices;
            OutputDevice.SelectedItem = info?.OutputDevices.FirstOrDefault(device => device.Index == (lastOutput ?? info.OutputId));

            AudioDevice[] monitors = info is null ? [] : [MonitorOff, .. info.OutputDevices];
            MonitorDevice.ItemsSource = monitors;
            MonitorDevice.SelectedItem = monitors.FirstOrDefault(device => device.Index == (lastMonitor ?? info?.MonitorId)) ?? monitors.FirstOrDefault();
        }
        finally
        {
            refreshingSelections = false;
        }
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

    private void SetReadyStatus()
    {
        SetStatus("엔진 연결됨", engineInfo?.Models.Length > 0
            ? "캐릭터, 마이크, 출력 장치를 선택하고 변조를 시작하세요."
            : "모델 추가를 눌러 원하는 캐릭터의 RVC ONNX 모델을 등록하세요.");
    }

    private void SetActiveStatus(ModelSlot model) => SetStatus($"{model.Label} · 변조 시작 요청됨",
        "말을 해서 출력 장치를 확인하세요. 소리가 들리지 않으면 VCClient 콘솔을 확인해 주세요.");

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
        Port.IsEnabled = !busy && !ownsAudio;
        ConnectButton.IsEnabled = Port.IsEnabled;
        ConnectButton.Content = connected ? "새로고침" : "엔진 연결";
        ImportButton.IsEnabled = canConfigure && engineInfo!.FreeSlots.Length > 0;
        Characters.IsEnabled = connected && !busy && !externalAudio && !stopUnconfirmed;
        InputDevice.IsEnabled = OutputDevice.IsEnabled = MonitorDevice.IsEnabled = canConfigure;
        EmptyModels.Text = connected ? "등록된 RVC 캐릭터가 없습니다." : "엔진에 연결하면 캐릭터 목록이 표시됩니다.";
        EmptyModels.Visibility = Characters.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ToggleButton.Content = ownsAudio ? "변조 중지" : "변조 시작";
        ToggleButton.IsEnabled = !busy && (ownsAudio || (canConfigure && Characters.SelectedItem is ModelSlot
            && InputDevice.SelectedItem is AudioDevice && OutputDevice.SelectedItem is AudioDevice));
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
                return;
            }

            await RunAsync("오디오 연결 종료 중", StopOwnedAudioAsync);
            if (!ownsAudio || MessageBox.Show(this,
                "앱에서 변조가 중지됐는지 확인할 수 없습니다. 창을 닫은 뒤 VCClient에서 오디오를 중지해 주세요. 창을 닫을까요?",
                "오디오 상태 확인 필요", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            {
                closing = true;
                Close();
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        engine?.Dispose();
        base.OnClosed(e);
    }
}
