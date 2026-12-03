# Voice Change

Voice Change는 등록한 RVC 캐릭터의 음색으로 마이크 음성을 실시간 변환하는 윈도우 앱입니다. WPF 앱은 같은 PC의 VCClient v2 엔진에서 모델과 오디오 장치를 제어합니다.

## 준비

- Windows와 [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/ko-kr/download/dotnet/8.0)이 필요합니다. 소스에서 빌드하려면 .NET 8 SDK를 설치하세요.
- [VCClient v2](https://github.com/w-okada/voice-changer/blob/master/README_en.md)의 Windows 패키지를 내려받아 압축을 풀고 `start_http.bat`을 실행합니다. 콘솔에 표시된 HTTP 포트를 확인합니다. 기본 포트는 `18888`입니다.
- 사용 권한이 있는 캐릭터별 RVC 모델을 준비합니다. 앱의 `모델 추가`는 VCClient v2가 지원하는 RVC `.onnx` 파일을 등록합니다. `.pth` 또는 별도의 `.index`가 필요한 모델은 VCClient 자체 모델 관리 화면에서 먼저 등록한 뒤 앱에서 새로고침하세요. 캐릭터 모델과 엔진은 별도로 준비해야 합니다.

## 소스에서 실행

저장소 루트에서 실행하세요.

```powershell
dotnet run --project src/VoiceChange/VoiceChange.csproj
```

실행 파일을 만들려면 다음 명령을 사용하세요. `VoiceChange.exe`는 함께 생성된 파일과 같은 폴더에 둡니다.

```powershell
dotnet publish src/VoiceChange/VoiceChange.csproj -c Release -o artifacts/VoiceChange
```

## 캐릭터 사용

1. 앱에 VCClient의 HTTP 포트를 입력하고 **엔진 연결**을 누릅니다.
2. **모델 추가**로 모델을 각각 등록합니다. `밝은 여성.onnx`, `차분한 남성.onnx`처럼 파일명을 지정하면 목록에서 구분할 수 있습니다.
3. 목록에서 캐릭터를 고르고 **마이크**와 **변환 음성 출력**을 선택합니다. 첫 동작 확인에는 헤드폰을 출력으로 선택하고 **별도 미리 듣기**를 끕니다.
4. **변조 시작**을 눌러 말해 봅니다. 실행 중에 다른 캐릭터를 선택하면 오디오를 잠시 중지하고 모델을 바꾼 뒤 시작합니다. 출력이 끊기거나 소리가 없으면 VCClient 콘솔에서 모델 및 장치 오류를 확인합니다.
5. **변조 중지**를 눌러 오디오를 정지합니다.

[VB-CABLE](https://vb-audio.com/Cable/)을 쓰는 경우 앱의 출력을 `CABLE Input`으로, 디스코드나 게임의 마이크를 `CABLE Output`으로 지정합니다. 헤드폰에서 동시에 듣고 싶다면 앱의 **별도 미리 듣기**에 헤드폰을 지정합니다.

VCClient의 브라우저 UI가 오디오를 제어하고 있다면 그쪽에서 먼저 중지하고 앱에서 새로고침하세요. Windows 장치 목록은 VCClient가 제공하며, 같은 장치에 여러 항목이 보이면 WASAPI 항목부터 시도할 수 있습니다.
