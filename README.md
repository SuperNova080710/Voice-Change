# Voice Change

Voice Change는 선택한 캐릭터의 음색으로 마이크 음성을 실시간 변조하는 윈도우 앱입니다.

## 다운로드 및 실행

1. [GitHub Releases](https://github.com/SuperNova080710/Voice-Change/releases)에서 원하는 버전의 `VoiceChange-v<버전>-windows-x64.zip`을 내려받습니다.
2. ZIP을 풀고 맨 위의 `VoiceChange.exe`를 실행합니다. 실행에 필요한 .NET 파일과 기본 음성 사진은 EXE 안에 포함되어 있습니다. `Guide` 폴더에는 사용 안내와 라이선스가 들어 있습니다.
3. **헤드폰으로 들어보기**에서 마이크와 헤드폰을 확인합니다. **남성**, **여성**, **로봇**, **악마** 중 카테고리를 고르고 원형 캐릭터를 누른 뒤 말하면 변조된 음성이 들립니다.

다른 캐릭터를 누르면 음성 효과가 바뀝니다. 카테고리 탭은 목록을 좁혀 보여주며 현재 음성은 계속 재생합니다. **변조 중지** 또는 `Esc`로 마이크 처리를 중지합니다. 기본 음성은 PC 안에서 처리되며 VCClient나 모델 다운로드가 필요 없습니다.

| 카테고리 | 기본 캐릭터 |
| --- | --- |
| 남성 | 귀여운 남자, 어린 소년, 낮은 남성 |
| 여성 | 귀여운 여자, 매혹적인 여성 |
| 로봇 | 귀여운 로봇, 중장갑 로봇 |
| 악마 | 장난꾸러기 악마, 군주 악마 |

## 디스코드나 게임에서 사용

1. 첫 화면에서 **디스코드·게임에 연결하기**를 누릅니다. 가상 케이블이 없다면 안내에서 [VB-CABLE](https://vb-audio.com/Cable/)을 받아 설치하고 Windows를 다시 시작한 뒤 **장치 다시 찾기**를 누릅니다.
2. Voice Change가 감지한 가상 케이블을 출력으로 선택합니다. 기본 VB-CABLE은 Voice Change 출력이 `CABLE Input`, 상대 앱의 마이크가 `CABLE Output`입니다. 여러 케이블 중 하나를 선택하면 그 장치에 맞는 상대 앱의 마이크 이름이 안내에 표시됩니다.
3. 디스코드의 **사용자 설정 → 음성 및 비디오 → 입력 장치**나 게임의 마이크 설정에서 안내에 표시된 장치를 선택합니다. 디스코드·게임의 출력은 헤드폰을 선택합니다.
4. 캐릭터 사진을 누르고 디스코드의 마이크 테스트에서 변조된 목소리를 확인합니다. 사용 모드를 전환하면 진행 중인 변조가 중지됩니다. 새 모드에서 사진을 다시 눌러 시작하세요.

## RVC 음성 모델 사용

특정 캐릭터의 RVC 모델로 바꾸려면 우측 상단의 **AI 모델**을 엽니다. 이 기능은 [VCClient v2](https://github.com/w-okada/voice-changer/blob/master/README_en.md)와 사용할 RVC 모델이 필요합니다.

1. **VCClient 받기**에서 Windows 패키지를 받아 압축을 풀고, **VCClient 실행**에서 `start_http.bat`을 선택합니다. 기본 포트는 `18888`이며, 다른 포트를 쓰면 **연결 설정 → 고급 설정**에서 바꿉니다.
2. **모델 추가**에서 RVC ONNX 파일을 선택합니다. `.pth`나 별도 `.index`가 필요한 모델은 VCClient 자체 화면에서 등록하고 AI 모델 화면의 **장치 새로고침**을 누릅니다.
3. 캐릭터, 마이크, 출력을 선택한 다음 **변조 시작**을 누릅니다. 가상 케이블로 전송하면서 헤드폰으로 듣고 싶다면 이 화면의 **별도 미리 듣기**에서 헤드폰을 선택합니다.

## 개발 및 버전 배포

Windows에서 [.NET 10 SDK](https://dotnet.microsoft.com/ko-kr/download/dotnet/10.0)를 준비한 뒤 저장소 루트에서 실행합니다.

```powershell
dotnet run --project src/VoiceChange/VoiceChange.csproj
pwsh -File scripts/Package-Windows.ps1
```

`VoiceChange.csproj`의 `Version`이 앱에 표시되며 ZIP 이름에도 사용됩니다. PR에서는 Windows 패키지를 빌드해 Actions에서 받을 수 있습니다. 기본 브랜치에 새 버전이 반영되면 같은 ZIP과 SHA-256 파일이 GitHub Releases의 `v<버전>`에 등록됩니다.
