# QuotaGlass

.NET 10, WPF, C#으로 만든 Windows용 AI 코딩 도구 사용량 오버레이 프로토타입입니다.

실행 시 로컬 설치 상태를 감지하며, 설치된 에이전트의 사용량 카드만 표시합니다.
Codex, Claude Code, GitHub Copilot, Antigravity CLI가 시스템에서 발견되지
않으면 메인 창의 `QuotaGlass 전용 CLI` 영역에서 앱 전용 복사본을 설치할 수
있습니다. 전용 CLI는 `%LOCALAPPDATA%\QuotaGlass\tools` 아래에만 저장되며
시스템 `PATH`나 전역 npm 설치를 변경하지 않습니다. 다운로드 파일은 공식
릴리스 메타데이터의 SHA-256 또는 SHA-512로 검증한 뒤 활성화합니다. 시스템
CLI가 나중에 설치되면 시스템 CLI를 우선 사용합니다.

현재 Codex는 공식 로컬 app-server를 초기화한 뒤 `account/read`로 인증 토큰을
갱신하고, `account/rateLimits/read`를 통해 실제 rate-limit 데이터와 남은
리셋 티켓 개수, 가장 이른 티켓 기한을 읽습니다. Desktop/별도 Codex 인증
저장소가 있으면 해당 `CODEX_HOME`을 먼저 시도하고, 이후 CLI 저장소와 기존
환경 fallback을 순서대로 시도합니다. 일시적인 app-server 오류는 제한된
retry/backoff로 재시도합니다.

Codex와 Claude Code에 보유 중인 리셋 티켓이 있으면 카드에 개수와 가장 이른
만료 시각이 표시되고 `티켓 사용` 버튼이 나타납니다. 버튼은 확인 대화상자를
거쳐서만 동작하며, 가장 빨리 만료되는 티켓부터 사용합니다(Claude는 서버가
지정한 다음 티켓과 같은 순서). 사용은 되돌릴 수 없고, 클릭 한 번마다 요청
ID를 하나만 만들어 중복 사용을 막습니다. Claude 티켓은 계정이 대상일 때만
표시되며, 한도에 도달해야 사용할 수 있는 티켓은 버튼이 비활성화되고 사유가
툴팁으로 표시됩니다.
JetBrains AI는 IDE의 로컬 quota 상태에서 월간
AI Credits와 다음 refill 시각을 읽습니다. Claude Code는 `auth status`로 구독
로그인을 확인한 뒤, Claude Desktop의 OS 보호 OAuth 캐시, CLI의 OAuth 인증 파일
순서로 Claude Code의 OAuth 사용량 endpoint를 직접 읽습니다. 두 API 경로가
일시적으로 실패하면 status-line JSON 캐시와 headless `/usage` 화면을 순서대로
fallback으로 사용합니다. Pro/Max 계정의 공식 status-line JSON인
`rate_limits.five_hour`와 `rate_limits.seven_day`도 계속 지원하며, 기존 status line은 브리지 뒤에 그대로
연결됩니다. 브리지는 별도 PowerShell 콘솔을 만들지 않고 QuotaGlass 실행 파일의
숨김 명령 모드에서 동작합니다. Antigravity는 공식 `agy` CLI가 자체 인증으로 제공하는 로컬
`RetrieveUserQuotaSummary` RPC를 통해 Gemini 및 Claude/GPT 모델 그룹의
5시간·주간 quota를 읽습니다. GitHub Copilot은 설치된 공식 Copilot CLI를
headless JSON-RPC 서버로 실행하고, 기존 로그인을 재사용하는
`account.getQuota`를 통해 Chat, 코드 완성 또는 AI Credits의 월간 잔량을
읽습니다. Cursor는 Cursor Agent CLI의 로컬 로그인 상태를 재사용해 CLI의
`/usage` 화면과 같은 `GetCurrentPeriodUsage`를 호출하고, 현재 결제 주기의
포함 사용량 잔량을 읽습니다.

전용 CLI 설치 후 인증이 필요하면 같은 영역의 `로그인/설정` 버튼을 사용합니다.
Copilot은 열린 터미널에서 `/login`을 입력해야 합니다. Cursor는 Windows에서
기존 Cursor 로그인 상태를 재사용하며 전용 CLI 설치 대상에 포함하지 않습니다.
JetBrains AI는 독립 CLI가 없어 설치된 IDE 플러그인의 quota 캐시를 계속
사용합니다.

릴리즈로 설치한 `QuotaGlass.exe`는 시작 시와 이후 6시간마다 GitHub Releases를
확인합니다. 새 버전이 있으면 위젯 컨텍스트 메뉴에 업데이트 항목이 나타나며,
선택하면 exe와 SHA-256을 확인한 뒤 앱을 자동으로 교체하고 재시작합니다.

제한 구간은 서비스에 고정하지 않습니다. Codex 어댑터는 현재 계정이 반환한
primary/secondary window를 meter로 변환합니다. 따라서 개인 계정의
`5시간 + 주간`과 팀 계정의 `월간` 제한을 같은 모델로 처리합니다.

## 핵심 표시 규칙

- 막대: 남은 사용량 비율
- `◆` 기준선: 제한 초기화까지 남은 시간 비율
- 막대 하단 눈금: 5시간 구간은 1시간 간격, 주간 구간은 하루 간격으로 표시
- 막대가 기준선보다 오른쪽: 현재 속도라면 안정권
- 막대가 기준선보다 5%p 이상 왼쪽: 예상보다 빠르게 소진 중

즉, 다음 식으로 공급자와 무관하게 속도를 판정합니다.

```text
pace delta = remaining usage ratio - remaining time ratio
```

시간 눈금은 기본으로 표시되며, 위젯 우클릭 메뉴의
`위젯 모양 > 사용량 시간 눈금 표시`에서 메인 창과 위젯의 눈금을 함께 켜고 끌 수 있습니다.

## 실행

```powershell
dotnet run --project .\src\QuotaGlass\QuotaGlass.csproj
```

실행하면 메인 창에서 감지된 에이전트별 사용량과 제한 초기화 기준을 한눈에 확인할 수 있습니다.

![QuotaGlass 메인 창에서 에이전트별 사용량을 확인하는 화면](docs/full.png)

위젯은 기본적으로 작업표시줄 안에서 드래그해 이동할 수 있으며, 컨텍스트 메뉴의
`화면 전체에서 자유롭게 이동`을 켜면 작업표시줄 밖의 모든 모니터 화면으로
이동할 수 있습니다. 이 모드에서는 작업표시줄이 자동 숨김이어도 위젯을 표시하고
항상 위에 유지합니다. 같은 메뉴의 `그래프 세로로 배치`를 켜면 provider 그래프를
  위아래로 쌓아 표시할 수 있습니다. `위젯 표시 항목`의
`CPU/메모리 그래프 표시`를 켜면 시스템 리소스 그래프를 함께 표시하며, 기본값은
숨김입니다. `위젯 투명도`에서 0%, 25%, 50%, 75%를 선택하고
  `위젯 배경 표시`를 끌 수 있습니다. 다른 앱을 클릭하거나 `—` 버튼을 누르면 알림 없이 트레이로
숨고, 트레이 아이콘을 클릭하면 다시 열립니다. 메인 창의 각 에이전트 카드에서
`접기`를 누르면 해당 카드를 숨길 수 있고, 아래쪽 `접은 에이전트` 목록을 클릭하면
다시 펼쳐집니다. 이 상태는 앱을 재시작해도 유지됩니다. 트레이 아이콘의 툴팁과
`사용량` 하위 메뉴에서도 현재 수치와 경고 상태를 확인할 수 있습니다.

자유 이동 모드에서는 위젯이 작은 형태로 축약되어 다른 창 위에 표시됩니다.

위젯 오른쪽에는 시스템 전체 CPU와 물리 메모리 사용률을 합친 스파크라인이 표시됩니다.
그래프가 표시 칸 전체를 사용하고 C/M 퍼센트는 그래프 위에 겹쳐 표시됩니다.
처음 실행할 때 즉시 메모리를 측정하고, 이후 CPU와 메모리 이력을 기본 5초마다 갱신합니다.
`위젯 표시 항목 > CPU/메모리 그래프 표시`의 하위 메뉴에서 갱신 주기를 0.5초, 1초, 2초, 5초, 10초로 선택할 수 있습니다.
같은 메뉴의 `카드 형식으로 표시`로 배경과 테두리가 있는 카드 표시를 켜거나 끌 수 있으며, 기본값은 켜짐입니다.
`그래프 아래 영역 채우기`와 `그래프 부드럽게 스크롤`의 기본값은 꺼짐입니다.
최근 24개 샘플을 그래프로 유지합니다.

![화면 위에 떠 있는 축약형 QuotaGlass 위젯](docs/floating.png)

고정 모드에서 위젯을 다른 모니터로 끌면 Windows의 `모든 디스플레이에 작업표시줄
표시` 옵션이 켜진 경우 해당 모니터의 작업표시줄로 이동하며, 옵션이 꺼져 있으면
메인 모니터의 작업표시줄에 남습니다.

작업표시줄에 고정된 위젯은 Windows 테마에 맞춰 밝은 테마와 어두운 테마로 표시됩니다.

| 밝은 테마 | 어두운 테마 |
| --- | --- |
| ![밝은 테마의 작업표시줄 위젯](docs/dock-1.png) | ![어두운 테마의 작업표시줄 위젯](docs/dock-2.png) |

## 실제 수집기 추가

`IUsageProvider.FetchAsync`를 구현한 다음 `MainViewModel`의 provider 목록에
등록합니다. 수집기는 서비스 고유 응답을 다음 공통 구조로 변환하면 됩니다.

- 남은 값과 전체 한도
- 제한 구간 시작 시각
- 초기화 시각
- 단위(percent, credits, requests 등)
