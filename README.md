# Voice Change

Voice Change는 선택한 캐릭터의 음색으로 마이크 음성을 실시간 변조하는 윈도우 앱입니다.

## 다운로드 및 실행

1. [GitHub Releases](https://github.com/SuperNova080710/Voice-Change/releases)에서 원하는 버전의 `VoiceChange-v<버전>-windows-x64.zip`을 내려받습니다.
2. ZIP 압축을 모두 풀고 `VoiceChange` 폴더의 `VoiceChange.exe`를 실행합니다. 배포 ZIP에 .NET Desktop Runtime이 포함되어 있습니다.
3. 처음 사용할 때는 앱에서 **VCClient 받기**를 눌러 VCClient v2의 Windows 패키지를 준비합니다. VCClient도 압축을 풀고, 앱의 **VCClient 실행**에서 그 폴더의 `start_http.bat`을 선택합니다. 앱이 연결될 때까지 기다립니다. 다음 실행부터는 선택한 파일을 기억합니다.

VCClient가 이미 실행 중이면 앱이 시작할 때 저장된 포트로 연결을 확인합니다. 기본 HTTP 포트는 `18888`입니다. VCClient가 다른 포트를 표시하면 **연결 설정 → 고급 설정**에서 번호를 입력하고 연결을 확인하세요.

## 캐릭터와 오디오 장치

1. **모델 추가**에서 사용할 RVC ONNX 파일을 선택합니다. 파일명을 `밝은 여성.onnx`, `차분한 남성.onnx`처럼 지정하면 목록에서 구분하기 쉽습니다. `.pth`나 별도 `.index`가 필요한 모델은 VCClient에서 등록하고 앱의 **연결 설정 → 장치 새로고침**으로 불러옵니다.
2. 캐릭터, 마이크, 변조 음성 출력을 선택합니다. 처음에는 출력을 헤드폰으로 설정하고 별도 미리 듣기를 끈 상태에서 확인하세요.
3. **변조 시작** 또는 `Ctrl + Enter`를 누르고 말해 봅니다. 실행 중 다른 캐릭터를 클릭하면 모델을 바꿔 다시 시작합니다. **변조 중지** 또는 `Ctrl + Enter`로 끌 수 있습니다.

디스코드나 게임에 보내려면 [VB-CABLE](https://vb-audio.com/Cable/)을 설치하고 앱의 출력을 `CABLE Input`으로, 디스코드나 게임의 마이크를 `CABLE Output`으로 설정합니다. 동시에 듣고 싶다면 앱의 별도 미리 듣기에 헤드폰을 지정하세요.

VCClient와 캐릭터 모델은 별도로 준비합니다. 기존 VCClient에서 변조 중이면 그쪽에서 먼저 중지한 뒤 장치 목록을 새로고침하세요.

## 개발 및 버전 배포

Windows에서 [.NET 10 SDK](https://dotnet.microsoft.com/ko-kr/download/dotnet/10.0)를 준비한 뒤 저장소 루트에서 실행합니다.

```powershell
dotnet run --project src/VoiceChange/VoiceChange.csproj
pwsh -File scripts/Package-Windows.ps1
```

`VoiceChange.csproj`의 `Version`이 앱에 표시되며 ZIP 이름에도 사용됩니다. PR에서는 Windows 패키지를 빌드해 Actions에서 받을 수 있습니다. 기본 브랜치에 새 버전이 반영되면 같은 ZIP과 SHA-256 파일이 GitHub Releases의 `v<버전>`에 등록됩니다.
