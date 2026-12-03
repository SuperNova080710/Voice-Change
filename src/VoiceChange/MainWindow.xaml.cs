using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace VoiceChange;

public partial class MainWindow : Window
{
    private static readonly AudioDevice MonitorOff = new(-1, "��� �� ��", "", 0);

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
        SetStatus("���� ���� ��� ��", "VCClient v2�� ������ ���� ���� ������ ���� �ּ���.");
        UpdateControls();
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(Port.Text, out var port) || port is < 1 or > 65535)
        {
            SetStatus("��Ʈ�� Ȯ���� �ּ���", "1���� 65535������ ��Ʈ ��ȣ�� �Է��ϼ���.");
            return;
        }

        await RunAsync("���� ���� ��", async () =>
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
                SetStatus("VCClient���� ����� ��� ��", "VCClient���� ���� ������ ������ ���� �� �ۿ��� ���ΰ�ħ�� ���� �ּ���.");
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

        var dialog = new OpenFileDialog { Title = "RVC �� �߰�", Filter = "RVC ONNX �� (*.onnx)|*.onnx", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        await RunAsync("�� �߰� ��", async () =>
        {
            var info = await engine.GetInfoAsync();
            ApplyInfo(info);
            var slot = info.FreeSlots.FirstOrDefault(-1);
            if (info.AudioRequested || slot < 0)
            {
                throw new InvalidDataException("������ �����ϰ� VCClient�� �� ������ �ִ��� Ȯ���� �ּ���.");
            }

            ApplyInfo(await engine.ImportModelAsync(dialog.FileName, slot), slot);
            SetReadyStatus();
        });
    }

    private async void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (ownsAudio)
        {
            await RunAsync("���� ���� ��", async () =>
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
            SetStatus("����� ��ġ�� Ȯ���� �ּ���", "���� �̸� ��⸦ ���ų� ��°� �ٸ� ��ġ�� ������ �ּ���.");
            return;
        }

        await RunAsync("���� �غ� ��", async () =>
        {
            var info = await engine.GetInfoAsync();
            if (info.AudioRequested)
            {
                ApplyInfo(info);
                throw new InvalidDataException("VCClient���� ���� ������ ������ �� ���ΰ�ħ�� ���� �ּ���.");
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
            await RunAsync("ĳ���� ��ȯ ��", async () =>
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
                SetStatus("����� ���� Ȯ�� �ʿ�", "���� ������ �ٽ� ���� �ּ���. ���� ������ ����ٸ� VCClient���� ���� ������ �ּ���.");
            }
            else
            {
                var detail = ex switch
                {
                    HttpRequestException or OperationCanceledException => "VCClient v2�� HTTP ���� ���� ������, ��Ʈ�� �´��� Ȯ���� �ּ���.",
                    InvalidDataException => ex.Message,
                    UnauthorizedAccessException or IOException => "�� ������ ���� ���߽��ϴ�. ���� ��ġ�� ���� ������ Ȯ���� �ּ���.",
                    _ => "VCClient �ְܼ� �ۿ� ������ �� �� ��ġ�� Ȯ���� �ּ���."
                };
                SetStatus("��û�� �Ϸ����� ���߽��ϴ�", detail);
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
        SetStatus("���� �����", engineInfo?.Models.Length > 0
            ? "ĳ����, ����ũ, ��� ��ġ�� �����ϰ� ������ �����ϼ���."
            : "�� �߰��� ���� ���ϴ� ĳ������ RVC ONNX ���� ����ϼ���.");
    }

    private void SetActiveStatus(ModelSlot model) => SetStatus($"{model.Label} �� ���� ���� ��û��",
        "���� �ؼ� ��� ��ġ�� Ȯ���ϼ���. �Ҹ��� �鸮�� ������ VCClient �ܼ��� Ȯ���� �ּ���.");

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
        ConnectButton.Content = connected ? "���ΰ�ħ" : "���� ����";
        ImportButton.IsEnabled = canConfigure && engineInfo!.FreeSlots.Length > 0;
        Characters.IsEnabled = connected && !busy && !externalAudio && !stopUnconfirmed;
        InputDevice.IsEnabled = OutputDevice.IsEnabled = MonitorDevice.IsEnabled = canConfigure;
        EmptyModels.Text = connected ? "��ϵ� RVC ĳ���Ͱ� �����ϴ�." : "������ �����ϸ� ĳ���� ����� ǥ�õ˴ϴ�.";
        EmptyModels.Visibility = Characters.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ToggleButton.Content = ownsAudio ? "���� ����" : "���� ����";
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

            await RunAsync("����� ���� ���� ��", StopOwnedAudioAsync);
            if (!ownsAudio || MessageBox.Show(this,
                "�ۿ��� ������ �����ƴ��� Ȯ���� �� �����ϴ�. â�� ���� �� VCClient���� ������� ������ �ּ���. â�� �������?",
                "����� ���� Ȯ�� �ʿ�", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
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
