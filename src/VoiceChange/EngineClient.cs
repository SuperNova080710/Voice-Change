using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VoiceChange;

internal sealed class EngineClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    private readonly HttpClient client;

    public EngineClient(int port, HttpMessageHandler? handler = null)
    {
        client = new HttpClient(handler ?? new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"),
            Timeout = TimeSpan.FromSeconds(45)
        };
    }

    public async Task<EngineInfo> GetInfoAsync(CancellationToken cancellation = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(4));
        using var response = await client.GetAsync("info", deadline.Token);
        return ReadInfo(await ReadResponseAsync(response, deadline.Token));
    }

    public async Task SetModelAsync(int slot)
    {
        var info = ReadInfo(await SetAsync("modelSlotIndex", slot));
        if (info.SelectedSlot != slot || !info.PipelineReady)
        {
            throw new InvalidDataException("엔진이 캐릭터를 불러오지 못했습니다. VCClient 콘솔을 확인해 주세요.");
        }
    }

    public async Task ConfigureAudioAsync(AudioDevice input, AudioDevice output, AudioDevice? monitor)
    {
        ReadInfo(await SetAsync("enableServerAudio", 1));
        ReadInfo(await SetAsync("passThrough", "false"));
        if (input.SampleRate > 0)
        {
            ReadInfo(await SetAsync("serverAudioSampleRate", (int)Math.Round(input.SampleRate)));
        }
        ReadInfo(await SetAsync("serverInputDeviceId", input.Index));
        ReadInfo(await SetAsync("serverOutputDeviceId", output.Index));
        var info = ReadInfo(await SetAsync("serverMonitorDeviceId", monitor?.Index ?? -1));
        if (info.InputId != input.Index || info.OutputId != output.Index || info.MonitorId != (monitor?.Index ?? -1))
        {
            throw new InvalidDataException("엔진이 선택한 오디오 장치를 적용하지 못했습니다.");
        }
    }

    public async Task SetRunningAsync(bool running)
    {
        var info = ReadInfo(await SetAsync("serverAudioStated", running ? 1 : 0));
        if (info.AudioRequested != running)
        {
            throw new InvalidDataException("엔진에서 오디오 상태 변경을 확인할 수 없습니다.");
        }
    }

    public async Task<EngineInfo> ImportModelAsync(string path, int slot)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension != ".onnx")
        {
            throw new InvalidDataException("RVC 호환 ONNX 모델 파일을 선택해 주세요.");
        }

        // The engine shares its upload directory across slots. A unique name keeps imports isolated.
        var name = $"voice-{Guid.NewGuid():N}{extension}";
        await using var stream = File.OpenRead(path);
        return await ImportModelAsync(stream, slot, name, Path.GetFileNameWithoutExtension(path));
    }

    public async Task<(EngineInfo Info, RvcModelLink Link)> PreparePackagedModelAsync(string path, string label)
    {
        await using var file = File.OpenRead(path);
        if (file.Length == 0) throw new InvalidDataException("동봉된 AI 모델 파일이 비어 있습니다.");

        var hash = Convert.ToHexString(await SHA256.HashDataAsync(file)).ToLowerInvariant();
        var name = $"voice-preset-{hash}.onnx";
        var info = await GetInfoAsync();
        if (info.AudioRequested)
            throw new InvalidDataException("VCClient에서 기존 변조를 중지한 뒤 다시 연결하세요.");

        var model = info.Models.FirstOrDefault(candidate => Path.GetFileName(candidate.ModelFile) == name);
        if (model is not null) return (info, new(model.SlotIndex, model.ModelFile));

        var slot = info.FreeSlots.FirstOrDefault(-1);
        if (slot < 0) throw new InvalidDataException("VCClient에 동봉 모델을 등록할 빈 슬롯이 없습니다.");

        file.Position = 0;
        info = await ImportModelAsync(file, slot, name, label);
        model = info.Models.FirstOrDefault(candidate => candidate.SlotIndex == slot && Path.GetFileName(candidate.ModelFile) == name)
            ?? throw new InvalidDataException("VCClient가 등록한 캐릭터 모델을 찾을 수 없습니다.");
        return (info, new(model.SlotIndex, model.ModelFile));
    }

    private async Task<EngineInfo> ImportModelAsync(Stream stream, int slot, string name, string label)
    {
        using var multipart = new MultipartFormDataContent();
        multipart.Add(new StringContent(name), "filename");
        multipart.Add(new StreamContent(stream), "file", name);
        using (var upload = await client.PostAsync("upload_file", multipart))
        {
            var result = await ReadResponseAsync(upload);
            if (result.ValueKind != JsonValueKind.Object || GetString(result, "status") != "OK")
            {
                throw new InvalidDataException("VCClient가 모델 파일을 받지 못했습니다.");
            }
        }

        var available = await GetInfoAsync();
        if (available.AudioRequested || !available.FreeSlots.Contains(slot))
            throw new InvalidDataException("변조가 시작됐거나 모델 슬롯이 사용 중입니다. 장치를 새로고침하고 다시 시도하세요.");

        var signature = JsonSerializer.Serialize(new
        {
            voiceChangerType = "RVC", slot, isSampleMode = false, sampleId = "",
            files = new[] { new { name, kind = "rvcModel", dir = "" } },
            @params = new Dictionary<string, string>()
        });
        // Some VCClient builds respond with JSON null to a successful manual load.
        await PostFormAsync("load_model", ("slot", slot.ToString(CultureInfo.InvariantCulture)), ("isHalf", "false"), ("params", signature));
        var info = await GetInfoAsync();
        if (!info.Models.Any(model => model.SlotIndex == slot && Path.GetFileName(model.ModelFile) == name))
        {
            throw new InvalidDataException("RVC 모델을 등록하지 못했습니다. VCClient 콘솔에서 모델 호환성을 확인해 주세요.");
        }

        var modelName = JsonSerializer.Serialize(new { slot, key = "name", val = label });
        return ReadInfo(await PostFormAsync("update_model_info", ("newData", modelName)));
    }

    private Task<JsonElement> SetAsync(string key, int value) => SetAsync(key, value.ToString(CultureInfo.InvariantCulture));

    private Task<JsonElement> SetAsync(string key, string value) => PostFormAsync("update_settings", ("key", key), ("val", value));

    private async Task<JsonElement> PostFormAsync(string route, params (string Key, string Value)[] fields)
    {
        using var form = new MultipartFormDataContent();
        foreach (var field in fields)
        {
            form.Add(new StringContent(field.Value), field.Key);
        }
        using var response = await client.PostAsync(route, form);
        return await ReadResponseAsync(response);
    }

    private static async Task<JsonElement> ReadResponseAsync(HttpResponseMessage response, CancellationToken cancellation = default)
    {
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellation);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellation);
        return json.RootElement.Clone();
    }

    private static EngineInfo ReadInfo(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object || GetString(json, "status") != "OK"
            || !json.TryGetProperty("modelSlots", out var models) || models.ValueKind != JsonValueKind.Array
            || !json.TryGetProperty("serverAudioStated", out _)
            || !json.TryGetProperty("serverAudioInputDevices", out _) || !json.TryGetProperty("serverAudioOutputDevices", out _))
        {
            throw new InvalidDataException("VCClient v2 엔진의 모델 또는 오디오 정보를 읽을 수 없습니다.");
        }

        var slots = models.EnumerateArray()
            .Where(slot => slot.ValueKind == JsonValueKind.Object && slot.TryGetProperty("slotIndex", out var index)
                && index.ValueKind == JsonValueKind.Number && index.TryGetInt32(out var slotNumber) && slotNumber >= 0)
            .Select(slot => slot.Deserialize<ModelSlot>(JsonOptions)!)
            .ToArray();
        return new EngineInfo(
            slots.Where(slot => slot.VoiceChangerType == "RVC" && !string.IsNullOrWhiteSpace(slot.ModelFile)).ToArray(),
            slots.Where(slot => string.IsNullOrEmpty(slot.VoiceChangerType)).Select(slot => slot.SlotIndex).ToArray(),
            ReadDevices(json, "serverAudioInputDevices"), ReadDevices(json, "serverAudioOutputDevices"),
            GetNumber(json, "modelSlotIndex"), json.TryGetProperty("pipelineInfo", out var pipeline) && pipeline.ValueKind == JsonValueKind.Object,
            GetNumber(json, "serverInputDeviceId"), GetNumber(json, "serverOutputDeviceId"),
            GetNumber(json, "serverMonitorDeviceId"), GetNumber(json, "serverAudioStated") == 1);
    }

    private static AudioDevice[] ReadDevices(JsonElement json, string field) =>
        json.GetProperty(field).Deserialize<AudioDevice[]?>(JsonOptions)?
            .OrderByDescending(device => device.HostAPI.Contains("WASAPI", StringComparison.OrdinalIgnoreCase))
            .ThenBy(device => device.Name).ToArray() ?? [];

    private static int GetNumber(JsonElement json, string key) =>
        json.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : -1;

    private static string? GetString(JsonElement json, string key) =>
        json.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public void Dispose() => client.Dispose();
}

internal sealed record ModelSlot(int SlotIndex, string? VoiceChangerType, string? Name, string ModelFile)
{
    public string Label => string.IsNullOrWhiteSpace(Name) ? $"RVC 모델 {SlotIndex + 1}" : Name;
    public string Detail => $"슬롯 {SlotIndex + 1}";
}

internal sealed record AudioDevice(int Index, string Name, string HostAPI, [property: JsonPropertyName("default_samplerate")] double SampleRate)
{
    public string Label => string.IsNullOrWhiteSpace(HostAPI) ? Name : $"{Name} · {HostAPI}";
}

internal sealed record EngineInfo(ModelSlot[] Models, int[] FreeSlots, AudioDevice[] InputDevices, AudioDevice[] OutputDevices,
    int SelectedSlot, bool PipelineReady, int InputId, int OutputId, int MonitorId, bool AudioRequested);
