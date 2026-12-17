using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using QuotaGlass.Models;
using QuotaGlass.Services;
using QuotaGlass.ViewModels;

if (args.Contains("--reset-credits", StringComparer.Ordinal))
{
    // 읽기 전용 실계정 확인. 리셋 티켓을 사용(claim)하는 호출은 하지 않는다.
    var liveCredits = await new ClaudeUsageApiClient()
        .FetchResetCreditsAsync(null, CancellationToken.None);
    Console.WriteLine(
        liveCredits is null
            ? "Claude 리셋 티켓: 없음 또는 조회 대상 아님"
            : $"Claude 리셋 티켓 {liveCredits.AvailableCount}장 · " +
              $"가장 이른 기한 {liveCredits.EarliestExpiresAt:O} · " +
              (liveCredits.Redeem is { } target
                  ? $"사용 대상 {target.Kind}/{target.Label} " +
                    $"남은 {target.ResetsLeft}장, 기한 {target.ExpiresAt:O}, " +
                    $"지금 사용 가능 {target.UsableNow}, " +
                    $"불가 사유 {target.UnavailableReason ?? "-"}"
                  : "사용 대상 없음"));
    return;
}

var now = new DateTimeOffset(2026, 7, 24, 12, 0, 0, TimeSpan.FromHours(9));
var meter = new UsageMeter(
    "test",
    "테스트 제한",
    30,
    100,
    "percent",
    now - TimeSpan.FromHours(4),
    now + TimeSpan.FromHours(6));

Require(Approximately(meter.RemainingRatio, 0.30), "남은 사용량 비율 계산");
Require(Approximately(meter.RemainingTimeRatio(now), 0.60), "남은 시간 비율 계산");
Require(Approximately(meter.PaceDelta(now), -0.30), "소진 속도 차이 계산");

Require(
    Approximately(
        SystemResourceMonitor.CalculateCpuUsage(
            100,
            200,
            300,
            110,
            240,
            360),
        90),
    "시스템 CPU 사용량 차이 계산");
var resourceUsage = new SystemResourceUsageViewModel();
resourceUsage.Apply(
    new SystemResourceSnapshot(
        now,
        42.5,
        61.2,
        8_000,
        16_000));
Require(
    resourceUsage.CpuUsageText == "43%" &&
    resourceUsage.MemoryUsageText == "61%" &&
    resourceUsage.CpuHistory.Count == 1 &&
    resourceUsage.MemoryHistory.Count == 1,
    "시스템 리소스 표시와 첫 이력 샘플");
var resourceTooltipChanges = new List<string?>();
resourceUsage.PropertyChanged += (_, e) => resourceTooltipChanges.Add(e.PropertyName);
resourceUsage.RefreshIntervalSeconds = 2;
Require(
    resourceUsage.ResourceToolTip.EndsWith("2초 간격", StringComparison.Ordinal) &&
    resourceUsage.CpuToolTip.EndsWith("2초 간격", StringComparison.Ordinal) &&
    resourceUsage.MemoryToolTip.EndsWith("2초 간격", StringComparison.Ordinal) &&
    resourceTooltipChanges.Contains(nameof(SystemResourceUsageViewModel.ResourceToolTip)) &&
    resourceUsage.CpuHistory.Count == 1,
    "갱신 주기 변경은 이력을 유지하고 툴팁에 즉시 반영");
for (var sample = 0; sample < SystemResourceUsageViewModel.MaxHistorySamples + 3; sample++)
{
    resourceUsage.Apply(
        new SystemResourceSnapshot(
            now.AddSeconds(sample + 1),
            sample,
            sample,
            1_000,
            2_000));
}
Require(
    resourceUsage.CpuHistory.Count == SystemResourceUsageViewModel.MaxHistorySamples &&
    resourceUsage.CpuHistory[0] == 3 &&
    resourceUsage.CpuHistory[^1] == 26,
    "시스템 리소스 이력 길이 제한");
var resourceMonitor = new SystemResourceMonitor();
var firstResourceSnapshot = resourceMonitor.Sample(now);
var secondResourceSnapshot = resourceMonitor.Sample(now.AddSeconds(5));
Require(
    firstResourceSnapshot.MemoryUsagePercent is >= 0 and <= 100 &&
    firstResourceSnapshot.TotalMemoryBytes > 0 &&
    secondResourceSnapshot.CpuUsagePercent is >= 0 and <= 100,
    "Windows 시스템 리소스 샘플 수집");

var viewModel = new MeterUsageViewModel(meter, now);
Require(viewModel.TimeDivisionCount == 0, "지원하지 않는 제한 구간에는 시간 눈금 생략");
Require(
    new MeterUsageViewModel(meter with { WindowStart = meter.ResetsAt.AddHours(-5) }, now).TimeDivisionCount == 5 &&
    new MeterUsageViewModel(meter with { WindowStart = meter.ResetsAt.AddDays(-7) }, now).TimeDivisionCount == 7,
    "이름과 무관하게 실제 제한 구간으로 시간 눈금 결정");
Require(viewModel.IsWarning, "5%p 초과 소진 경고");
Require(viewModel.StatusText.Contains("30％p", StringComparison.Ordinal), "경고 차이 표시");
Require(
    viewModel.RemainingWithResetText == "30% · 6시간 0분 후 초기화",
    "보조 meter 잔여량과 초기화까지 남은 시간 표시");

var refreshService = new UsageRefreshService(MockUsageProvider.CreateDefaults());
var snapshots = await refreshService.RefreshAsync(CancellationToken.None);
var streamedResults = new List<UsageRefreshResult>();
await foreach (var result in refreshService.RefreshAsCompletedAsync(
                   CancellationToken.None))
{
    streamedResults.Add(result);
}

Require(snapshots.Count == 6, "기본 provider 개수");
Require(streamedResults.Count == 6, "provider 완료 순서 갱신 개수");
var filteredResults = new List<UsageRefreshResult>();
await foreach (var result in refreshService.RefreshAsCompletedAsync(
                   providerId => providerId != "claude-code",
                   CancellationToken.None))
{
    filteredResults.Add(result);
}
Require(
    filteredResults.Count == 5 &&
    filteredResults.All(result => result.Snapshot.Provider != "claude-code"),
    "숨긴 provider 갱신 제외");
Require(
    streamedResults.Select(result => result.ProviderIndex).Distinct().Count() == 6,
    "provider 완료 순서 갱신 인덱스");
Require(
    !MainViewModel.ShouldRefreshProvider(
        "claude-code",
        new HashSet<string>(["claude-code"]),
        new HashSet<string>()),
    "메인 창과 위젯에서 모두 숨긴 provider 갱신 생략");
Require(
    MainViewModel.ShouldRefreshProvider(
        "claude-code",
        new HashSet<string>(["claude-code"]),
        new HashSet<string>(["claude-code"])),
    "메인 창에서 접어도 위젯 표시 provider 갱신");
Require(
    MainViewModel.ShouldRefreshProvider(
        "claude-code",
        new HashSet<string>(),
        new HashSet<string>()),
    "위젯에서 숨겨도 메인 창 표시 provider 갱신");
Require(snapshots.All(snapshot => snapshot.Meters.Count > 0), "provider별 meter 생성");
var providerViewModels = snapshots
    .Select(snapshot => new ProviderUsageViewModel(snapshot, now))
    .ToArray();
Require(
    providerViewModels.All(provider => provider.HasVectorIcon),
    "제공된 에이전트 SVG geometry 연결");
Require(
    snapshots.Single(snapshot => snapshot.Provider == "claude-code").Meters.Count == 2,
    "Claude Code 5시간/주간 meter");
var claudeViewModel = providerViewModels.Single(provider =>
    provider.Provider == "claude-code");
Require(
    claudeViewModel.PrimaryMeter?.Label == "주간" &&
    claudeViewModel.SecondaryMeters.Single().Label == "5시간",
    "메인 창은 긴 리셋 주기를 큰 meter로 표시");
Require(
    claudeViewModel.CompactMeters.Select(meter => meter.Label)
        .SequenceEqual(["5시간", "주간"]),
    "위젯은 긴 리셋 주기를 아래에 표시");
Require(
    claudeViewModel.CompactToolTip.IndexOf("5시간", StringComparison.Ordinal) <
    claudeViewModel.CompactToolTip.IndexOf("주간", StringComparison.Ordinal),
    "위젯 tooltip도 짧은 리셋 주기부터 표시");
var lastKnownClaude = snapshots.Single(snapshot =>
    snapshot.Provider == "claude-code");
var transientClaudeFailure = new UsageSnapshot(
    lastKnownClaude.Provider,
    lastKnownClaude.DisplayName,
    lastKnownClaude.IconText,
    lastKnownClaude.AccountLabel,
    [],
    now,
    "Claude Code auth status",
    UsageSnapshotState.Error,
    "Claude Code /usage 응답 시간 초과");
var preservedClaude = MainViewModel.PreserveLastUsage(
    transientClaudeFailure,
    lastKnownClaude);
Require(
    preservedClaude.Meters.Count == lastKnownClaude.Meters.Count &&
    preservedClaude.StatusMessage?.Contains(
        "마지막 정상값 표시",
        StringComparison.Ordinal) == true,
    "Claude 일시 실패 시 마지막 정상 사용량 보존");
var availableWithoutMeters = transientClaudeFailure with
{
    State = UsageSnapshotState.Available
};
Require(
    MainViewModel.PreserveLastUsage(
            availableWithoutMeters,
            lastKnownClaude)
        .Meters.Count == 0,
    "정상 상태의 빈 meter는 임의 보존하지 않음");
var codex = snapshots.Single(snapshot => snapshot.Provider == "codex");
Require(codex.AccountLabel.Contains("팀", StringComparison.Ordinal), "Codex 팀 계정");
Require(
    codex.Meters is [{ Id: "monthly" }],
    "팀 Codex 월간 meter");
using (var codexInitializeDocument = JsonDocument.Parse(
           CodexAppServerUsageProvider.BuildInitializeRequest()))
{
    Require(
        codexInitializeDocument.RootElement.GetProperty("method")
            .GetString() == "initialize" &&
        codexInitializeDocument.RootElement.GetProperty("id").GetInt32() == 1,
        "Codex app-server initialize 요청");
}
using (var codexInitializedDocument = JsonDocument.Parse(
           CodexAppServerUsageProvider.BuildInitializedNotification()))
{
    Require(
        !codexInitializedDocument.RootElement.TryGetProperty("id", out _) &&
        codexInitializedDocument.RootElement.GetProperty("method")
            .GetString() == "initialized",
        "Codex app-server initialized notification");
}
using (var codexAccountDocument = JsonDocument.Parse(
           CodexAppServerUsageProvider.BuildAccountReadRequest()))
{
    Require(
        codexAccountDocument.RootElement.GetProperty("method")
            .GetString() == "account/read" &&
        codexAccountDocument.RootElement.GetProperty("params")
            .GetProperty("refreshToken").GetBoolean(),
        "Codex account refresh 요청");
}
using (var codexRateLimitsDocument = JsonDocument.Parse(
           CodexAppServerUsageProvider.BuildRateLimitsReadRequest()))
{
    Require(
        codexRateLimitsDocument.RootElement.GetProperty("method")
            .GetString() == "account/rateLimits/read" &&
        codexRateLimitsDocument.RootElement.GetProperty("id").GetInt32() == 3,
        "Codex rate-limit API 요청");
}

const string codexResetCreditsFixture =
    """
    {
      "rateLimitResetCredits": {
        "availableCount": 3,
        "credits": [
          {
            "id": "later",
            "status": "available",
            "expiresAt": 1785438000
          },
          {
            "id": "redeemed",
            "status": "redeemed",
            "expiresAt": 1784000000
          },
          {
            "id": "earlier",
            "status": "available",
            "expiresAt": 1784876400
          }
        ]
      }
    }
    """;
using (var codexResetCreditsDocument = JsonDocument.Parse(
           codexResetCreditsFixture))
{
    var resetCredits = CodexRateLimitResetCreditParser.Parse(
        codexResetCreditsDocument.RootElement);
    Require(resetCredits?.AvailableCount == 3, "Codex 리셋 티켓 잔여 개수");
    Require(
        resetCredits?.EarliestExpiresAt ==
        DateTimeOffset.FromUnixTimeSeconds(1784876400),
        "Codex 가장 이른 리셋 티켓 기한");

    var resetCreditsViewModel = new ProviderUsageViewModel(
        codex with { ResetCredits = resetCredits },
        now);
    Require(
        resetCreditsViewModel.ResetCreditSummaryText?.Contains(
            "리셋 티켓 3장",
            StringComparison.Ordinal) == true,
        "Codex 리셋 티켓 카드 문구");
}

const string copilotQuotaFixture =
    """
    {
      "quotaSnapshots": {
        "chat": {
          "isUnlimitedEntitlement": false,
          "entitlementRequests": 200,
          "usedRequests": 35,
          "remainingPercentage": 82.5,
          "resetDate": "2026-08-01T00:00:00Z"
        },
        "completions": {
          "isUnlimitedEntitlement": false,
          "entitlementRequests": 2000,
          "usedRequests": 500,
          "remainingPercentage": 75,
          "resetDate": "2026-08-01T00:00:00Z"
        },
        "premium_interactions": {
          "isUnlimitedEntitlement": false,
          "entitlementRequests": 0,
          "usedRequests": 0,
          "remainingPercentage": 0
        }
      }
    }
    """;
using (var copilotDocument = JsonDocument.Parse(copilotQuotaFixture))
{
    var copilotMeters = GitHubCopilotQuotaParser.Parse(
        copilotDocument.RootElement,
        now);
    Require(copilotMeters.Count == 2, "GitHub Copilot quota meter 개수");
    Require(
        Approximately(
            copilotMeters.Single(item => item.Id == "chat").RemainingRatio,
            0.825),
        "GitHub Copilot Chat 잔량");
}

const string cursorUsageFixture =
    """
    {
      "billingCycleStart": "1783786404220",
      "billingCycleEnd": "1786464804220",
      "planUsage": {
        "autoPercentUsed": 8,
        "apiPercentUsed": 17,
        "totalPercentUsed": 25
      }
    }
    """;
using (var cursorDocument = JsonDocument.Parse(cursorUsageFixture))
{
    var cursorMeters = CursorUsageParser.Parse(
        cursorDocument.RootElement,
        now);
    Require(cursorMeters.Count == 1, "Cursor 월간 meter 개수");
    Require(
        Approximately(cursorMeters[0].RemainingRatio, 0.75),
        "Cursor 월간 포함량 잔량");
    Require(
        cursorMeters[0].ResetsAt > cursorMeters[0].WindowStart,
        "Cursor 결제 주기 시각");
}

var installations = new AgentInstallationDetector().Detect();
Require(
    installations.Select(item => item.ProviderId).Distinct().Count() ==
    installations.Count,
    "설치 감지 결과 중복 없음");
Require(
    FullscreenWindowDetector.CoversMonitor(
        0, 0, 2560, 1440,
        0, 0, 2560, 1440),
    "전체 화면 창 감지");
Require(
    FullscreenWindowDetector.CoversMonitor(
        -1, -1, 2561, 1441,
        0, 0, 2560, 1440),
    "모니터보다 큰 전체 화면 창 감지");
Require(
    FullscreenWindowDetector.CoversMonitor(
        1, 1, 2559, 1439,
        0, 0, 2560, 1440),
    "전체 화면 경계 오차 허용");
Require(
    !FullscreenWindowDetector.CoversMonitor(
        0, 0, 2560, 1400,
        0, 0, 2560, 1440),
    "작업표시줄을 제외한 최대화 창은 전체 화면에서 제외");
Require(
    TaskbarVisibilityDetector.HasVisibleThickness(
        0, 1400, 2560, 1440,
        0, 0, 2560, 1440),
    "자동 숨김 작업표시줄 노출 감지");
Require(
    !TaskbarVisibilityDetector.HasVisibleThickness(
        0, 1438, 2560, 1478,
        0, 0, 2560, 1440),
    "자동 숨김 작업표시줄 숨김 감지");
Require(
    TaskbarVisibilityDetector.HasVisibleThickness(
        0, 0, 40, 1440,
        0, 0, 2560, 1440),
    "세로 작업표시줄 노출 감지");
Require(
    !TaskbarVisibilityDetector.HasVisibleThickness(
        -38, 0, 2, 1440,
        0, 0, 2560, 1440),
    "세로 작업표시줄 숨김 감지");

const string claudeStatusLineFixture =
    """
    {
      "rate_limits": {
        "five_hour": {
          "used_percentage": 23.5,
          "resets_at": 1784876400
        },
        "seven_day": {
          "used_percentage": 41.2,
          "resets_at": 1785438000
        }
      }
    }
    """;
var claudeMeters = ClaudeRateLimitParser.Parse(claudeStatusLineFixture);
var claudeUsageApiFixture =
    $$"""
    {
      "five_hour": {
        "utilization": 23.5,
        "resets_at": "{{now.AddHours(4):O}}"
      },
      "seven_day": {
        "utilization": 41.2,
        "resets_at": "{{now.AddDays(3):O}}"
      }
    }
    """;
var claudeApiMeters = ClaudeRateLimitParser.Parse(claudeUsageApiFixture);
Require(claudeApiMeters.Count == 2, "Claude usage API meter 개수");
Require(
    Approximately(
        claudeApiMeters.Single(item => item.Label == "5시간").RemainingRatio,
        0.765),
    "Claude usage API 5시간 잔량");
Require(
    Approximately(
        claudeApiMeters.Single(item => item.Label == "주간").RemainingRatio,
        0.588),
    "Claude usage API 주간 잔량");
var claudeFullQuotaFixture =
    """
    {
      "five_hour": {
        "utilization": 0,
        "resets_at": null
      },
      "seven_day": {
        "utilization": 41.2,
        "resets_at": "2026-08-22T16:00:00Z"
      }
    }
    """;
var claudeFullQuotaMeters = ClaudeRateLimitParser.Parse(
    claudeFullQuotaFixture,
    now);
var claudeFullQuotaFiveHour = claudeFullQuotaMeters.Single(
    item => item.Label == "5시간");
Require(
    claudeFullQuotaFiveHour.IsReset &&
    Approximately(claudeFullQuotaFiveHour.RemainingRatio, 1),
    "Claude 잔여 100% 5시간 meter 보존");
var claudeFullStatusLineFixture =
    """
    {
      "rate_limits": {
        "five_hour": {
          "used_percentage": 0,
          "resets_at": null
        },
        "seven_day": {
          "used_percentage": 12,
          "resets_at": 1787450400
        }
      }
    }
    """;
Require(
    ClaudeRateLimitParser.Parse(
            claudeFullStatusLineFixture,
            now)
        .Any(item =>
            item.Label == "5시간" &&
            item.IsReset &&
            Approximately(item.RemainingRatio, 1)),
    "Claude status-line 잔여 100% 5시간 meter 보존");
var claudeNullWindowFixture =
    """
    {
      "five_hour": null,
      "seven_day": {
        "utilization": 12,
        "resets_at": "2026-08-22T16:00:00Z"
      }
    }
    """;
Require(
    ClaudeRateLimitParser.Parse(
            claudeNullWindowFixture,
            now)
        .Any(item =>
            item.Label == "5시간" &&
            item.IsReset &&
            Approximately(item.RemainingRatio, 1)),
    "Claude null 5시간 window 보존");
await RunClaudeUsageApiClientTests();
await RunClaudeCredentialFallbackTests();
await RunClaudeDesktopCredentialStoreTests();
var cachedWorkingDirectoryFixture = System.Text.Json.JsonSerializer.Serialize(
    new { cwd = Environment.CurrentDirectory });
Require(
    string.Equals(
        ClaudeCodeUsageProvider.ReadCachedWorkingDirectory(
            cachedWorkingDirectoryFixture),
        Environment.CurrentDirectory,
        StringComparison.OrdinalIgnoreCase),
    "Claude 캐시에 기록된 신뢰 작업 폴더 사용");
Require(claudeMeters.Count == 2, "Claude status-line rate limit 개수");
Require(
    Approximately(
        claudeMeters.Single(item => item.Label == "5시간").RemainingRatio,
        0.765),
    "Claude 5시간 잔량");
Require(
    Approximately(
        claudeMeters.Single(item => item.Label == "주간").RemainingRatio,
        0.588),
    "Claude 주간 잔량");
Require(
    ClaudeCodeUsageProvider.IsStatusLineCacheFresh(
        now.AddMinutes(-9),
        now),
    "Claude status-line 최신 캐시 허용");
Require(
    !ClaudeCodeUsageProvider.IsStatusLineCacheFresh(
        now.AddMinutes(-11),
        now),
    "Claude status-line 오래된 캐시 거부");
Require(
    !ClaudeCodeUsageProvider.IsStatusLineCacheFresh(
        now.AddMinutes(1),
        now),
    "Claude status-line 미래 시각 캐시 거부");

const string claudeUsageScreenFixture =
    """
    Current session
    81% 81% used
    Resets 2:59pm (Asia/Seoul)
    Current week (all models)
    32% 32% used
    Resets Jul 26, 10:59am (Asia/Seoul)
    """;
var claudeScreenMeters = ClaudeUsageScreenParser.Parse(
    claudeUsageScreenFixture,
    now);
Require(claudeScreenMeters.Count == 2, "Claude /usage 화면 meter 개수");
Require(
    ClaudeCodeUsageProvider.HasCompleteUsageScreen(
        claudeUsageScreenFixture,
        now),
    "Claude /usage 화면 완료 즉시 감지");
Require(
    !ClaudeCodeUsageProvider.HasCompleteUsageScreen(
        "Current session\n81% used\nResets 2:59pm (Asia/Seoul)",
        now),
    "Claude /usage 부분 화면을 완료로 오인하지 않음");
Require(
    !ClaudeCodeUsageProvider.HasFinishedUsageRefresh(
        claudeUsageScreenFixture,
        now),
    "Claude /usage 최초 캐시 화면을 갱신 완료로 오인하지 않음");
Require(
    !ClaudeCodeUsageProvider.HasFinishedUsageRefresh(
        $"{claudeUsageScreenFixture}\nRefreshing…",
        now),
    "Claude /usage 갱신 중 화면 대기");
Require(
    ClaudeCodeUsageProvider.HasFinishedUsageRefresh(
        $"{claudeUsageScreenFixture}\nRefreshing…\n" +
        "Showing last-known usage (could not refresh)",
        now),
    "Claude /usage 갱신 실패 후 마지막 값 사용");
Require(
    ClaudeCodeUsageProvider.HasFinishedUsageRefresh(
        $"{claudeUsageScreenFixture}\nRefreshing…\n" +
        claudeUsageScreenFixture.Replace("81%", "83%"),
        now),
    "Claude /usage 갱신 후 다시 그린 최신 화면 감지");
Require(
    Approximately(
        claudeScreenMeters.Single(item => item.Label == "5시간")
            .RemainingRatio,
        0.19),
    "Claude /usage 5시간 잔량");

var expiredClaudeScreenMeters = ClaudeUsageScreenParser.Parse(
    claudeUsageScreenFixture,
    now.AddHours(3));
Require(
    expiredClaudeScreenMeters
        .Single(item => item.Label == "5시간")
        .ResetsAt < now.AddHours(3),
    "Claude /usage 지난 5시간 reset을 다음 날로 오인하지 않음");

var reconciledClaudeMeters =
    ClaudeCodeUsageProvider.ReconcileExpiredMeters(
        expiredClaudeScreenMeters,
        claudeMeters,
        now.AddDays(30));
Require(
    reconciledClaudeMeters.Count == 0,
    "Claude 만료 meter를 100%로 추정하지 않음");

var partialClaudeMeters =
    ClaudeCodeUsageProvider.ReconcileExpiredMeters(
        claudeScreenMeters.Where(item => item.Label == "5시간").ToArray(),
        claudeMeters,
        now);
Require(
    partialClaudeMeters.Count == 2 &&
    partialClaudeMeters.Any(item => item.Label == "주간"),
    "Claude 최신 캐시로 일시적인 부분 파싱 보완");

RunStatusLineInstallerTests();
RunCollapsedProviderStoreTests();
RunTaskbarWidgetSettingsTests();
RunManagedCliTests();
RunAppUpdateTests();

const string antigravityQuotaFixture =
    """
    {
      "response": {
        "groups": [
          {
            "displayName": "Gemini Models",
            "buckets": [
              {
                "bucketId": "gemini-weekly",
                "window": "weekly",
                "remainingFraction": 0.75,
                "resetTime": "2026-07-31T05:44:03Z"
              },
              {
                "bucketId": "gemini-5h",
                "window": "5h",
                "remainingFraction": 0.40,
                "resetTime": "2026-07-24T10:44:03Z"
              }
            ]
          },
          {
            "displayName": "Claude and GPT models",
            "buckets": [
              {
                "bucketId": "claude-gpt-weekly",
                "window": "weekly",
                "remainingFraction": 0,
                "resetTime": "2026-07-30T05:44:03Z"
              }
            ]
          }
        ]
      }
    }
    """;
var antigravityMeters = AntigravityQuotaParser.Parse(
    antigravityQuotaFixture);
Require(antigravityMeters.Count == 3, "Antigravity quota bucket 개수");
var antigravityWidget = new ProviderUsageViewModel(
    snapshots.Single(snapshot => snapshot.Provider == "antigravity") with { Meters = antigravityMeters },
    now);
Require(
    antigravityWidget.CompactMeters.Select(meter => meter.CompactLabel)
        .SequenceEqual(["5H G", "주간 G", "주간 C/G"]),
    "Antigravity 위젯에서 모델별 한도 3개 구분");
Require(
    Approximately(
        antigravityMeters.Single(item => item.Id == "gemini-5h")
            .RemainingRatio,
        0.40),
    "Antigravity 5시간 잔량");
const string antigravityCsrfToken = "test-csrf-token";
var antigravityStartInfo = new ProcessStartInfo();
AntigravityUsageProvider.AddCliCsrfArguments(
    antigravityStartInfo,
    antigravityCsrfToken);
Require(
    antigravityStartInfo.ArgumentList.SequenceEqual(
        ["--csrf_token", antigravityCsrfToken]),
    "Antigravity CLI CSRF 실행 인자");
using (var antigravityRequest = new HttpRequestMessage())
{
    AntigravityUsageProvider.AddCliCsrfHeader(
        antigravityRequest,
        antigravityCsrfToken);
    Require(
        antigravityRequest.Headers.TryGetValues(
            "X-Codeium-Csrf-Token",
            out var csrfValues) &&
        csrfValues.SequenceEqual([antigravityCsrfToken]),
        "Antigravity quota RPC CSRF 헤더");
}

// ---- 리셋 티켓: Claude 상태 파서 / 선택 규칙 / claim 흐름 (실계정 호출 없음) ----
const string claudeResetFixture =
    """
    {
      "five_hour": { "utilization": 10, "resets_at": "2026-12-01T16:00:00Z" },
      "cedar_ember": {
        "eligible": true,
        "at_limit": true,
        "exhausted": ["five_hour"],
        "next_grant_id": "grant-b",
        "grants": [
          {
            "id": "grant-a", "label": "주간 리셋", "type": "weekly",
            "resets_total": 2, "resets_left": 2,
            "ends_at": "2026-12-20T00:00:00Z",
            "paused": false, "usable_now": true, "use_requires_limit": true
          },
          {
            "id": "grant-b", "label": "5시간 리셋", "type": "session",
            "resets_total": 1, "resets_left": 1,
            "ends_at": "2026-12-05T00:00:00Z",
            "paused": false, "usable_now": true, "use_requires_limit": true
          },
          {
            "id": "grant-c", "label": "만료됨", "type": "session",
            "resets_total": 1, "resets_left": 1,
            "ends_at": "2020-01-01T00:00:00Z",
            "paused": false, "usable_now": false
          },
          {
            "id": "grant-d", "label": "일시중지", "type": "weekly",
            "resets_total": 1, "resets_left": 1,
            "ends_at": "2026-12-02T00:00:00Z",
            "paused": true, "usable_now": false
          },
          {
            "id": "grant-e", "label": "소진", "type": "weekly",
            "resets_total": 1, "resets_left": 0,
            "ends_at": "2026-12-01T00:00:00Z",
            "paused": false, "usable_now": false
          }
        ]
      }
    }
    """;
var claudeResetNow = new DateTimeOffset(
    2026, 11, 25, 0, 0, 0, TimeSpan.Zero);
var claudeResetStatus = ClaudeResetCreditParser.Parse(claudeResetFixture);
Require(claudeResetStatus is not null, "Claude 리셋 티켓 상태 파싱");
var claudeResetSummary = claudeResetStatus!.ToSummary(claudeResetNow);
Require(
    claudeResetSummary?.AvailableCount == 3,
    "Claude 리셋 티켓 개수는 사용 가능한 grant의 resets_left 합계");
Require(
    claudeResetSummary?.EarliestExpiresAt ==
    DateTimeOffset.Parse("2026-12-05T00:00:00Z"),
    "Claude 가장 이른 만료는 사용 가능한 티켓 기준");
Require(
    claudeResetSummary?.Redeem?.GrantId == "grant-b",
    "Claude 사용 대상은 서버 next_grant_id이자 가장 빨리 만료되는 티켓");

var claudeResetNoNext = ClaudeResetCreditParser.Parse(
    claudeResetFixture.Replace(
        "\"next_grant_id\": \"grant-b\"",
        "\"next_grant_id\": null"));
Require(
    claudeResetNoNext!.SelectTarget(claudeResetNow)?.Id == "grant-b",
    "next_grant_id가 없으면 만료가 가장 빠른 티켓 선택");
Require(
    ClaudeResetCreditParser.Parse(
        """{"cedar_ember":{"eligible":false,"ineligible_reason":"surface","grants":[]}}""")
    is null,
    "비대상 계정은 리셋 티켓 표시 안 함");
Require(
    ClaudeResetCreditParser.Parse("""{"five_hour":{}}""") is null,
    "cedar_ember 블록 없으면 null");
Require(
    ClaudeResetCreditParser.Parse(
        """{"cedar_ember":{"eligible":true,"grants":[]}}""")
        !.ToSummary(claudeResetNow) is null,
    "보유 티켓이 없으면 요약 없음");

var claudeResetViewModel = new ProviderUsageViewModel(
    new UsageSnapshot(
        "claude-code",
        "Claude Code",
        "C",
        "test",
        [],
        claudeResetNow,
        "test",
        ResetCredits: claudeResetSummary),
    claudeResetNow,
    _ => Task.CompletedTask);
Require(
    claudeResetViewModel.ResetCreditSummaryText?.Contains(
        "리셋 티켓 3장",
        StringComparison.Ordinal) == true,
    "Claude 리셋 티켓 카드 문구");
Require(
    claudeResetViewModel.HasRedeemOption &&
    claudeResetViewModel.RedeemCommand!.CanExecute(null),
    "사용 가능한 티켓이 있으면 사용 버튼 활성화");
var blockedResetViewModel = new ProviderUsageViewModel(
    new UsageSnapshot(
        "claude-code",
        "Claude Code",
        "C",
        "test",
        [],
        claudeResetNow,
        "test",
        ResetCredits: claudeResetSummary! with
        {
            Redeem = claudeResetSummary.Redeem! with
            {
                UsableNow = false,
                UnavailableReason = "needs_limit"
            }
        }),
    claudeResetNow,
    _ => Task.CompletedTask);
Require(
    !blockedResetViewModel.RedeemCommand!.CanExecute(null) &&
    blockedResetViewModel.RedeemToolTip!.Contains(
        "한도에 도달",
        StringComparison.Ordinal),
    "usable_now=false면 버튼 비활성화 및 사유 표시");

Require(
    ClaudeUsageApiClient.ParseClaimResponse(
        HttpStatusCode.OK,
        """{"result":"reset","resets_left":2}""") is
    { Outcome: ResetClaimOutcome.Success, ResetsLeft: 2 },
    "claim 성공 응답 파싱");
Require(
    ClaudeUsageApiClient.ParseClaimResponse(
        HttpStatusCode.OK,
        """{"result":"not_limited"}""").Outcome ==
    ResetClaimOutcome.NotLimited,
    "claim not_limited 응답 파싱");
Require(
    ClaudeUsageApiClient.ParseClaimResponse(
        HttpStatusCode.TooManyRequests,
        null).Outcome == ResetClaimOutcome.RateLimited,
    "claim 429 처리");
Require(
    ClaudeUsageApiClient.ParseClaimResponse(
        HttpStatusCode.OK,
        "not json").Outcome == ResetClaimOutcome.Error,
    "claim 깨진 응답은 오류 처리");

{
    var claimRequests = new List<(string Method, string Url, string? Body)>();
    var claimHandler = new StubHttpMessageHandler(request =>
    {
        var url = request.RequestUri!.ToString();
        var body = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
        claimRequests.Add((request.Method.Method, url, body));
        string json;
        if (url.Contains("/api/oauth/usage", StringComparison.Ordinal))
        {
            json = claudeResetFixture.Replace(
                "2026-12-05T00:00:00Z",
                DateTimeOffset.UtcNow.AddDays(10).ToString("O"));
        }
        else if (url.EndsWith("/api/oauth/profile", StringComparison.Ordinal))
        {
            json = """{"organization":{"uuid":"org-123"}}""";
        }
        else
        {
            json = """{"result":"reset","resets_left":2}""";
        }

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    });
    using var claimClient = new HttpClient(claimHandler);
    var claimExpiration = DateTimeOffset.UtcNow
        .AddHours(1)
        .ToUnixTimeMilliseconds();
    var claimApiClient = new ClaudeUsageApiClient(
        claimClient,
        [new FixedClaudeCredentialStore("claim-token", claimExpiration)]);

    var claimed = await claimApiClient.ClaimResetAsync(
        "grant-b",
        "request-1",
        "2.1.229",
        CancellationToken.None);
    var claimPost = claimRequests.Single(item => item.Method == "POST");
    Require(
        claimed.Outcome == ResetClaimOutcome.Success,
        "claim 흐름 성공");
    Require(
        claimPost.Url ==
        "https://api.anthropic.com/api/organizations/org-123/reset_rate_limits",
        "claim 요청 URL은 프로필의 organization uuid 사용");
    using (var claimBody = JsonDocument.Parse(claimPost.Body!))
    {
        Require(
            claimBody.RootElement.GetProperty("program").GetString() ==
            "cedar_ember" &&
            claimBody.RootElement.GetProperty("grant_id").GetString() ==
            "grant-b" &&
            claimBody.RootElement.GetProperty("request_id").GetString() ==
            "request-1",
            "claim 요청 본문(program/grant_id/request_id)");
    }

    claimRequests.Clear();
    var unusable = await claimApiClient.ClaimResetAsync(
        "grant-d",
        "request-2",
        "2.1.229",
        CancellationToken.None);
    Require(
        unusable.Outcome == ResetClaimOutcome.NotUsable &&
        claimRequests.All(item => item.Method == "GET"),
        "일시중지/사용 불가 티켓은 POST를 보내지 않음");

    claimRequests.Clear();
    var unknown = await claimApiClient.ClaimResetAsync(
        "no-such-grant",
        "request-3",
        "2.1.229",
        CancellationToken.None);
    Require(
        unknown.Outcome == ResetClaimOutcome.Unavailable &&
        claimRequests.All(item => item.Method == "GET"),
        "알 수 없는 grant는 POST를 보내지 않음");
}

// ---- 리셋 티켓: Codex 사용 대상 선택 / consume 요청 ----
using (var codexRedeemDocument = JsonDocument.Parse(
           """
           {
             "rateLimitResetCredits": {
               "availableCount": 3,
               "credits": [
                 { "id": "late", "status": "available", "title": "나중",
                   "resetType": "weekly", "expiresAt": 1790000000 },
                 { "id": "never", "status": "available", "expiresAt": null },
                 { "id": "soon", "status": "available", "title": "곧 만료",
                   "resetType": "fiveHour", "expiresAt": 1784876400 },
                 { "id": "used", "status": "redeemed", "expiresAt": 1700000000 }
               ]
             }
           }
           """))
{
    var codexRedeemSummary = CodexRateLimitResetCreditParser.Parse(
        codexRedeemDocument.RootElement);
    Require(
        codexRedeemSummary?.Redeem?.GrantId == "soon" &&
        codexRedeemSummary.EarliestExpiresAt ==
        DateTimeOffset.FromUnixTimeSeconds(1784876400),
        "Codex 사용 대상은 가장 빨리 만료되는 available 티켓");
}

using (var consumeRequest = JsonDocument.Parse(
           CodexAppServerUsageProvider.BuildConsumeResetCreditRequest(
               "soon",
               "key-1")))
{
    var consumeParams = consumeRequest.RootElement.GetProperty("params");
    Require(
        consumeRequest.RootElement.GetProperty("method").GetString() ==
        "account/rateLimitResetCredit/consume" &&
        consumeParams.GetProperty("creditId").GetString() == "soon" &&
        consumeParams.GetProperty("idempotencyKey").GetString() == "key-1",
        "Codex consume 요청 형식");
}

using (var consumeReset = JsonDocument.Parse("""{"outcome":"reset"}"""))
using (var consumeNothing = JsonDocument.Parse(
           """{"outcome":"nothingToReset"}"""))
{
    Require(
        CodexAppServerUsageProvider.DescribeConsumeOutcome(
            consumeReset.RootElement).Succeeded &&
        !CodexAppServerUsageProvider.DescribeConsumeOutcome(
            consumeNothing.RootElement).Succeeded,
        "Codex consume 결과 해석");
}

if (args.Contains("--integration", StringComparer.Ordinal))
{
    var installedProviders = UsageProviderFactory.CreateInstalledProviders();
    var actualSnapshots = await new UsageRefreshService(installedProviders)
        .RefreshAsync(CancellationToken.None);

    foreach (var snapshot in actualSnapshots)
    {
        Console.WriteLine(
            $"{snapshot.DisplayName}: {snapshot.State} " +
            $"({snapshot.Meters.Count} meter)" +
            (snapshot.Meters.Count == 0
                ? string.Empty
                : $" · {string.Join(
                    ", ",
                    snapshot.Meters.Select(meter =>
                        $"{meter.Label} {meter.RemainingRatio:P0}"))}") +
            (string.IsNullOrWhiteSpace(snapshot.StatusMessage)
                ? string.Empty
                : $" · {snapshot.StatusMessage}"));
    }

    var actualClaude = actualSnapshots.Single(snapshot =>
        snapshot.Provider == "claude-code");
    Require(
        actualClaude.State == UsageSnapshotState.Available &&
        actualClaude.Meters.Count == 2,
        "Claude Team 실제 사용량");
    Require(
        actualClaude.Meters.Select(meter => meter.Label).Distinct().Count() ==
        actualClaude.Meters.Count,
        "Claude 5시간/주간 제한 중복 없음");

    var actualCodex = actualSnapshots.Single(snapshot =>
        snapshot.Provider == "codex");
    Require(
        actualCodex.State == UsageSnapshotState.Available,
        "Codex app-server 실제 사용량");
    Require(
        actualCodex.Meters.Any(meter => meter.Label == "월간"),
        "팀 Codex 월간 window");

    var actualJetBrains = actualSnapshots.Single(snapshot =>
        snapshot.Provider == "jetbrains");
    Require(
        actualJetBrains.State == UsageSnapshotState.Available,
        "JetBrains AI 로컬 quota");
    Require(
        actualJetBrains.Meters.Any(meter => meter.Unit == "credits"),
        "JetBrains AI credits meter");

    var actualAntigravity = actualSnapshots.Single(snapshot =>
        snapshot.Provider == "antigravity");
    Require(
        actualAntigravity.State == UsageSnapshotState.Available &&
        actualAntigravity.Meters.Count >= 2,
        "Antigravity 모델 그룹별 실제 quota");

    var actualCopilot = actualSnapshots.Single(snapshot =>
        snapshot.Provider == "github-copilot");
    Require(
        actualCopilot.State == UsageSnapshotState.Available &&
        actualCopilot.Meters.Count > 0,
        "GitHub Copilot CLI 실제 quota");

    var actualCursor = actualSnapshots.Single(snapshot =>
        snapshot.Provider == "cursor");
    Require(
        actualCursor.State == UsageSnapshotState.Available &&
        actualCursor.Meters.Count > 0,
        "Cursor CLI 실제 사용량");
}

var uiTestRoot = Path.Combine(
    Path.GetTempPath(),
    $"QuotaGlass.App.{Guid.NewGuid():N}");
var previousUiSettingsPath = Environment.GetEnvironmentVariable(
    "QUOTAGLASS_CLAUDE_SETTINGS_PATH");
var previousUiStateDirectory = Environment.GetEnvironmentVariable(
    "QUOTAGLASS_STATE_DIRECTORY");
try
{
    Environment.SetEnvironmentVariable(
        "QUOTAGLASS_CLAUDE_SETTINGS_PATH",
        Path.Combine(uiTestRoot, ".claude", "settings.json"));
    Environment.SetEnvironmentVariable(
        "QUOTAGLASS_STATE_DIRECTORY",
        Path.Combine(uiTestRoot, "state"));

    var exitCompleted = false;
    Exception? exitFailure = null;
    var exitThread = new Thread(() =>
    {
        try
        {
            var application = new QuotaGlass.App();
            application.EnforceSingleInstance = false;
            application.ForceProcessExitOnShutdown = false;
            application.InitializeComponent();
            application.Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                () =>
                {
                    var mainWindowField = typeof(QuotaGlass.App).GetField(
                        "_mainWindow",
                        System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic);
                    var widget = application.MainWindow;
                    Require(
                        mainWindowField?.GetValue(application) is null &&
                        widget is QuotaGlass.TaskbarWidgetWindow
                        {
                            IsVisible: true
                        },
                        "앱 시작 시 메인 창 지연 생성 및 위젯 표시");
                    var openMenuMethod = typeof(
                        QuotaGlass.TaskbarWidgetWindow).GetMethod(
                        "OpenFullWindowMenuItem_Click",
                        System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic);
                    openMenuMethod?.Invoke(
                        widget,
                        [widget, new System.Windows.RoutedEventArgs()]);
                    Require(
                        mainWindowField?.GetValue(application) is
                            QuotaGlass.MainWindow
                        {
                            IsVisible: true
                        },
                        "위젯 클릭 시 메인 창 지연 생성");

                    var dismissMethod = typeof(QuotaGlass.App).GetMethod(
                        "DismissFullWindow",
                        System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic);
                    dismissMethod?.Invoke(application, null);
                    Require(
                        mainWindowField?.GetValue(application) is null &&
                        widget.IsVisible,
                        "메인 창 닫을 때 객체 해제 및 위젯 유지");

                    var exitMenuMethod = typeof(
                        QuotaGlass.TaskbarWidgetWindow).GetMethod(
                        "ExitMenuItem_Click",
                        System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic);
                    exitMenuMethod?.Invoke(
                        widget,
                        [widget, new System.Windows.RoutedEventArgs()]);
                });
            application.Run();
            exitCompleted = true;
        }
        catch (Exception exception)
        {
            exitFailure = exception;
        }
    });
    exitThread.SetApartmentState(ApartmentState.STA);
    exitThread.Start();
    Require(
        exitThread.Join(TimeSpan.FromSeconds(10)) &&
        exitCompleted &&
        exitFailure is null,
        $"작업표시줄 위젯 종료 시 WPF 메시지 루프 종료{(
            exitFailure is null ? string.Empty : $" · {exitFailure.Message}")}");
}
finally
{
    Environment.SetEnvironmentVariable(
        "QUOTAGLASS_CLAUDE_SETTINGS_PATH",
        previousUiSettingsPath);
    Environment.SetEnvironmentVariable(
        "QUOTAGLASS_STATE_DIRECTORY",
        previousUiStateDirectory);
    if (Directory.Exists(uiTestRoot))
    {
        Directory.Delete(uiTestRoot, recursive: true);
    }
}

Console.WriteLine("QuotaGlass smoke tests passed.");
return;

void RunStatusLineInstallerTests()
{
    var root = Path.Combine(
        Path.GetTempPath(),
        $"QuotaGlass.StatusLine.{Guid.NewGuid():N}");
    var stateDirectory = Path.Combine(root, "state");
    var settingsPath = Path.Combine(root, ".claude", "settings.json");
    Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
    var previousSettingsPath = Environment.GetEnvironmentVariable(
        "QUOTAGLASS_CLAUDE_SETTINGS_PATH");
    var previousStateDirectory = Environment.GetEnvironmentVariable(
        "QUOTAGLASS_STATE_DIRECTORY");
    var previousExecutablePath = Environment.GetEnvironmentVariable(
        "QUOTAGLASS_EXECUTABLE_PATH");

    try
    {
        Environment.SetEnvironmentVariable(
            "QUOTAGLASS_CLAUDE_SETTINGS_PATH",
            settingsPath);
        Environment.SetEnvironmentVariable(
            "QUOTAGLASS_STATE_DIRECTORY",
            stateDirectory);
        var executablePath = Path.Combine(root, "QuotaGlass.exe");
        Environment.SetEnvironmentVariable(
            "QUOTAGLASS_EXECUTABLE_PATH",
            executablePath);

        var bridgeConfigurationPath = Path.Combine(
            stateDirectory,
            "claude-statusline-bridge.json");

        File.WriteAllText(settingsPath, """{ "theme": "dark" }""");
        ClaudeStatusLineInstaller.EnsureInstalled();

        var settings = ReadJsonObject(settingsPath);
        Require(
            ReadCommand(settings)?.Contains(
                executablePath,
                StringComparison.Ordinal) == true,
            "status line 미설정 시 bridge 명령 등록");
        Require(
            ReadCommand(settings)?.Contains(
                ClaudeStatusLineInstaller.BridgeMarker,
                StringComparison.OrdinalIgnoreCase) == true,
            "status line bridge WinExe 내부 명령 등록");
        Require(
            ReadCommand(settings)?.Contains(
                "powershell",
                StringComparison.OrdinalIgnoreCase) == false,
            "status line bridge PowerShell 콘솔 제거");
        Require(
            settings["theme"]?.GetValue<string>() == "dark",
            "설치 시 기존 설정 보존");
        Require(
            !File.Exists(bridgeConfigurationPath),
            "신규 설치 시 원본 명령 없음");

        var installedCommand = ReadCommand(settings);
        ClaudeStatusLineInstaller.EnsureInstalled();
        Require(
            ReadCommand(ReadJsonObject(settingsPath)) == installedCommand,
            "재실행 시 bridge 중첩 없음");

        File.WriteAllText(
            settingsPath,
            """{ "statusLine": { "type": "command", "command": "my-status.exe" } }""");
        ClaudeStatusLineInstaller.EnsureInstalled();
        Require(
            ReadCommand(ReadJsonObject(settingsPath))?.Contains(
                ClaudeStatusLineInstaller.BridgeMarker,
                StringComparison.Ordinal) == true,
            "기존 status line 래핑");
        Require(
            ReadJsonObject(bridgeConfigurationPath)["originalCommand"]
                ?.GetValue<string>() == "my-status.exe",
            "기존 status line 명령 보존");

        File.Delete(bridgeConfigurationPath);
        const string payload =
            """
            {
              "model": { "display_name": "Opus 5" },
              "workspace": { "current_dir": "D:\\work\\QuotaGlass" },
              "rate_limits": {
                "five_hour": { "used_percentage": 12.5, "resets_at": 1784876400 }
              }
            }
            """;
        using var output = new StringWriter();
        var bridgeExitCode = ClaudeStatusLineBridge.Run(
            new StringReader(payload),
            output,
            stateDirectory);
        var statusLineOutput = output.ToString();
        var cachePath = Path.Combine(stateDirectory, "claude-rate-limits.json");
        Require(bridgeExitCode == 0, "WinExe bridge 정상 종료");
        Require(
            File.Exists(cachePath),
            "WinExe bridge가 rate limit 캐시 기록");
        Require(
            ClaudeRateLimitParser.Parse(File.ReadAllText(cachePath)).Count == 1,
            "캐시된 rate limit 파싱");
        Require(
            statusLineOutput.Contains("Opus 5", StringComparison.Ordinal) &&
            statusLineOutput.Contains("QuotaGlass", StringComparison.Ordinal),
            "원본 명령이 없을 때 기본 status line 출력");

        var bridgeStartInfo = new System.Diagnostics.ProcessStartInfo
        {
            FileName = Path.Combine(AppContext.BaseDirectory, "QuotaGlass.exe"),
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
        };
        bridgeStartInfo.ArgumentList.Add(
            ClaudeStatusLineInstaller.BridgeMarker);
        bridgeStartInfo.Environment["QUOTAGLASS_STATE_DIRECTORY"] =
            stateDirectory;
        using var bridgeProcess = System.Diagnostics.Process.Start(
            bridgeStartInfo)
            ?? throw new InvalidOperationException(
                "WinExe status-line bridge를 시작하지 못했습니다.");
        var bridgeErrorTask = bridgeProcess.StandardError.ReadToEndAsync();
        bridgeProcess.StandardInput.Write(payload);
        bridgeProcess.StandardInput.Close();
        var processOutput = bridgeProcess.StandardOutput.ReadToEnd();
        bridgeProcess.WaitForExit();
        var processError = bridgeErrorTask.GetAwaiter().GetResult();
        Require(
            bridgeProcess.ExitCode == 0 &&
            processOutput.Contains("Opus 5", StringComparison.Ordinal),
            $"WinExe bridge 표준 입출력 연결{(
                string.IsNullOrWhiteSpace(processError)
                    ? string.Empty
                    : $" · {processError.Trim()}")}");

        var shellStartInfo = new System.Diagnostics.ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("COMSPEC")
                       ?? "cmd.exe",
            Arguments = $"/d /s /c \"\"{Path.Combine(AppContext.BaseDirectory, "QuotaGlass.exe")}\" {ClaudeStatusLineInstaller.BridgeMarker}\"",
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
        };
        shellStartInfo.Environment["QUOTAGLASS_STATE_DIRECTORY"] =
            stateDirectory;
        using var shellProcess = System.Diagnostics.Process.Start(
            shellStartInfo)
            ?? throw new InvalidOperationException(
                "쉘 경유 WinExe status-line bridge를 시작하지 못했습니다.");
        var shellErrorTask = shellProcess.StandardError.ReadToEndAsync();
        shellProcess.StandardInput.Write(payload);
        shellProcess.StandardInput.Close();
        var shellOutput = shellProcess.StandardOutput.ReadToEnd();
        shellProcess.WaitForExit();
        var shellError = shellErrorTask.GetAwaiter().GetResult();
        Require(
            shellProcess.ExitCode == 0 &&
            shellOutput.Contains("Opus 5", StringComparison.Ordinal),
            $"Claude 쉘 호출 방식의 bridge 표준 입출력 연결{(
                string.IsNullOrWhiteSpace(shellError)
                    ? string.Empty
                    : $" · {shellError.Trim()}")}");
    }
    finally
    {
        Environment.SetEnvironmentVariable(
            "QUOTAGLASS_CLAUDE_SETTINGS_PATH",
            previousSettingsPath);
        Environment.SetEnvironmentVariable(
            "QUOTAGLASS_STATE_DIRECTORY",
            previousStateDirectory);
        Environment.SetEnvironmentVariable(
            "QUOTAGLASS_EXECUTABLE_PATH",
            previousExecutablePath);
        try
        {
            Directory.Delete(root, true);
        }
        catch (IOException)
        {
            // 임시 폴더 정리는 실패해도 테스트 결과에 영향을 주지 않는다.
        }
    }

    static JsonObject ReadJsonObject(string path) =>
        JsonNode.Parse(File.ReadAllText(path))
            ?.AsObject()
        ?? throw new InvalidOperationException($"JSON 객체 아님: {path}");

    static string? ReadCommand(JsonObject settings) =>
        settings["statusLine"]?["command"]?.GetValue<string>();

}

void RunCollapsedProviderStoreTests()
{
    var root = Path.Combine(
        Path.GetTempPath(),
        $"QuotaGlass.CollapsedProviders.{Guid.NewGuid():N}");
    var settingsPath = Path.Combine(root, "collapsed-providers.json");

    try
    {
        CollapsedProviderStore.Save(
            settingsPath,
            ["cursor", "codex", "cursor", ""]);
        var restoredProviderIds = CollapsedProviderStore.Load(settingsPath);

        Require(
            restoredProviderIds.SetEquals(["codex", "cursor"]),
            "접은 에이전트 상태 저장 및 복원");
    }
    finally
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

void RunTaskbarWidgetSettingsTests()
{
    var root = Path.Combine(
        Path.GetTempPath(),
        $"QuotaGlass.WidgetSettings.{Guid.NewGuid():N}");
    var settingsPath = Path.Combine(root, "widget-transparency.txt");
    var backgroundSettingsPath = Path.Combine(
        root,
        "widget-background-enabled.txt");
    var monitorSettingsPath = Path.Combine(
        root,
        "widget-monitor-position.txt");
    var resourceMetricsSettingsPath = Path.Combine(
        root,
        "widget-resource-metrics.txt");
    var timeMarkersSettingsPath = Path.Combine(root, "widget-time-markers.txt");
    var resourceRefreshSettingsPath = Path.Combine(root, "widget-resource-refresh.txt");
    var resourceCardSettingsPath = Path.Combine(root, "widget-resource-card.txt");

    try
    {
        Require(
            TaskbarWidgetSettingsStore.LoadTimeMarkersEnabled(timeMarkersSettingsPath) &&
            TaskbarWidgetSettingsStore.LoadResourceRefreshIntervalSeconds(resourceRefreshSettingsPath) == 5,
            "새 표시 설정이 없는 기존 설치의 기본값");
        Require(
            TaskbarWidgetSettingsStore.LoadResourceMetricsCardEnabled(resourceCardSettingsPath),
            "CPU/메모리 카드 표시 기본값은 켜짐");
        foreach (var enabled in new[] { false, true })
        {
            TaskbarWidgetSettingsStore.SaveResourceMetricsCardEnabled(resourceCardSettingsPath, enabled);
            Require(
                TaskbarWidgetSettingsStore.LoadResourceMetricsCardEnabled(resourceCardSettingsPath) == enabled,
                "CPU/메모리 카드 표시 설정 저장 및 복원");
        }
        File.WriteAllText(resourceCardSettingsPath, "invalid");
        Require(
            TaskbarWidgetSettingsStore.LoadResourceMetricsCardEnabled(resourceCardSettingsPath),
            "CPU/메모리 카드 설정 손상 시 기본값 복원");
        TaskbarWidgetSettingsStore.SaveTimeMarkersEnabled(timeMarkersSettingsPath, false);
        TaskbarWidgetSettingsStore.SaveResourceRefreshIntervalSeconds(resourceRefreshSettingsPath, 2);
        Require(
            !TaskbarWidgetSettingsStore.LoadTimeMarkersEnabled(timeMarkersSettingsPath) &&
            TaskbarWidgetSettingsStore.LoadResourceRefreshIntervalSeconds(resourceRefreshSettingsPath) == 2,
            "시간 눈금과 리소스 갱신 주기 저장 및 복원");
        TaskbarWidgetSettingsStore.SaveResourceRefreshIntervalSeconds(resourceRefreshSettingsPath, 0.5);
        Require(
            File.ReadAllText(resourceRefreshSettingsPath) == "0.5" &&
            TaskbarWidgetSettingsStore.LoadResourceRefreshIntervalSeconds(resourceRefreshSettingsPath) == 0.5,
            "0.5초 갱신 주기 저장 및 복원");
        foreach (var invalidInterval in new[] { "0", "-1", "3", "invalid", "999999999999" })
        {
            File.WriteAllText(resourceRefreshSettingsPath, invalidInterval);
            Require(
                TaskbarWidgetSettingsStore.LoadResourceRefreshIntervalSeconds(resourceRefreshSettingsPath) == 5,
                "잘못된 리소스 갱신 주기는 기본값으로 복원");
        }
        File.WriteAllText(timeMarkersSettingsPath, "invalid");
        Require(
            TaskbarWidgetSettingsStore.LoadTimeMarkersEnabled(timeMarkersSettingsPath),
            "손상된 시간 눈금 설정은 기본값으로 복원");

        Require(
            TaskbarWidgetSettingsStore.LoadTransparencyPercent(settingsPath) ==
            0,
            "위젯 투명도 기본값");

        Require(
            TaskbarWidgetSettingsStore.LoadBackgroundEnabled(
                backgroundSettingsPath),
            "위젯 배경 기본값");

        Require(
            !TaskbarWidgetSettingsStore.LoadResourceMetricsEnabled(
                resourceMetricsSettingsPath),
            "CPU/메모리 그래프 기본 숨김");

        TaskbarWidgetSettingsStore.SaveTransparencyPercent(settingsPath, 50);
        Require(
            TaskbarWidgetSettingsStore.LoadTransparencyPercent(settingsPath) ==
            50,
            "위젯 투명도 저장 및 복원");

        File.WriteAllText(settingsPath, "150");
        Require(
            TaskbarWidgetSettingsStore.LoadTransparencyPercent(settingsPath) ==
            100,
            "위젯 투명도 상한 보정");

        File.WriteAllText(settingsPath, "-10");
        Require(
            TaskbarWidgetSettingsStore.LoadTransparencyPercent(settingsPath) ==
            0,
            "위젯 투명도 하한 보정");

        TaskbarWidgetSettingsStore.SaveBackgroundEnabled(
            backgroundSettingsPath,
            false);
        Require(
            !TaskbarWidgetSettingsStore.LoadBackgroundEnabled(
                backgroundSettingsPath),
            "위젯 배경 제거 상태 저장 및 복원");

        File.WriteAllText(backgroundSettingsPath, "invalid");
        Require(
            TaskbarWidgetSettingsStore.LoadBackgroundEnabled(
                backgroundSettingsPath),
            "위젯 배경 설정 오류 시 기본값");

        TaskbarWidgetSettingsStore.SaveResourceMetricsEnabled(
            resourceMetricsSettingsPath,
            true);
        Require(
            TaskbarWidgetSettingsStore.LoadResourceMetricsEnabled(
                resourceMetricsSettingsPath),
            "CPU/메모리 그래프 표시 상태 저장 및 복원");

        TaskbarWidgetSettingsStore.SaveResourceMetricsEnabled(
            resourceMetricsSettingsPath,
            false);
        Require(
            !TaskbarWidgetSettingsStore.LoadResourceMetricsEnabled(
                resourceMetricsSettingsPath),
            "CPU/메모리 그래프 숨김 상태 저장 및 복원");

        File.WriteAllText(resourceMetricsSettingsPath, "invalid");
        Require(
            !TaskbarWidgetSettingsStore.LoadResourceMetricsEnabled(
                resourceMetricsSettingsPath),
            "CPU/메모리 그래프 설정 오류 시 기본값");

        TaskbarWidgetPlacementStore.SaveTaskbarMonitorPosition(
            monitorSettingsPath,
            -1920,
            120);
        var monitorPosition =
            TaskbarWidgetPlacementStore.LoadTaskbarMonitorPosition(
                monitorSettingsPath);
        Require(
            monitorPosition is
            { X: -1920, Y: 120 },
            "위젯 작업표시줄 모니터 위치 저장 및 복원");
    }
    finally
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

void RunManagedCliTests()
{
    const string githubReleaseFixture =
        """
        {
          "tag_name": "v1.2.3",
          "assets": [
            {
              "name": "tool-win32-x64.zip",
              "browser_download_url": "https://github.com/example/tool.zip",
              "digest": "sha256:0123456789abcdef"
            }
          ]
        }
        """;
    var githubRelease = ManagedCliInstaller.ParseGitHubRelease(
        githubReleaseFixture,
        "tool-win32-x64.zip");
    Require(
        githubRelease.Version == "v1.2.3" && githubRelease.IsZip &&
        githubRelease.ExpectedHash == "0123456789abcdef",
        "GitHub 관리 CLI 릴리스 파싱");

    const string claudeManifestFixture =
        """
        {
          "platforms": {
            "win32-x64": { "checksum": "aabbcc" }
          }
        }
        """;
    var claudeRelease = ManagedCliInstaller.ParseClaudeRelease(
        "2.3.4",
        claudeManifestFixture,
        "win32-x64",
        "https://downloads.example/releases");
    Require(
        claudeRelease.DownloadUrl.AbsoluteUri.EndsWith(
            "/2.3.4/win32-x64/claude.exe",
            StringComparison.Ordinal) &&
        claudeRelease.ExpectedHash == "aabbcc",
        "Claude 관리 CLI 릴리스 파싱");

    const string antigravityManifestFixture =
        """
        {
          "version": "1.4.0",
          "url": "https://downloads.example/agy.exe",
          "sha512": "ddeeff"
        }
        """;
    var antigravityRelease = ManagedCliInstaller.ParseAntigravityRelease(
        antigravityManifestFixture);
    Require(
        antigravityRelease.Version == "1.4.0" &&
        antigravityRelease.ExpectedHash == "ddeeff",
        "Antigravity 관리 CLI 릴리스 파싱");

    var root = Path.Combine(
        Path.GetTempPath(),
        $"QuotaGlass.ManagedCli.{Guid.NewGuid():N}");
    try
    {
        var executablePath = Path.Combine(
            root,
            "codex",
            "v1",
            "codex.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(executablePath)!);
        File.WriteAllBytes(executablePath, [0x4d, 0x5a]);
        ManagedCliStore.Activate(
            root,
            "codex",
            "v1",
            executablePath);
        Require(
            ManagedCliStore.FindExecutable(root, "codex") == executablePath,
            "관리 CLI 활성 버전 복원");

        var previousToolsDirectory = Environment.GetEnvironmentVariable(
            "QUOTAGLASS_TOOLS_DIRECTORY");
        var previousPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable(
                "QUOTAGLASS_TOOLS_DIRECTORY",
                root);
            Environment.SetEnvironmentVariable("PATH", string.Empty);
            var managedCodex = new AgentInstallationDetector()
                .Detect()
                .Single(installation => installation.ProviderId == "codex");
            Require(
                managedCodex.ExecutablePath == executablePath,
                "시스템 PATH 부재 시 관리 CLI fallback");
        }
        finally
        {
            Environment.SetEnvironmentVariable(
                "QUOTAGLASS_TOOLS_DIRECTORY",
                previousToolsDirectory);
            Environment.SetEnvironmentVariable("PATH", previousPath);
        }

        var archivePath = Path.Combine(root, "unsafe.zip");
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            archive.CreateEntry("../escape.exe");
        }

        var rejectedUnsafeArchive = false;
        try
        {
            ManagedCliInstaller.ExtractZipSafely(
                archivePath,
                Path.Combine(root, "extract"));
        }
        catch (InvalidDataException)
        {
            rejectedUnsafeArchive = true;
        }

        Require(rejectedUnsafeArchive, "관리 CLI Zip Slip 차단");
    }
    finally
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

void RunAppUpdateTests()
{
    const string executableHash =
        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    const string githubReleaseFixture =
        $$"""
        {
          "tag_name": "v1.2.4",
          "html_url": "https://github.com/jinjaeyeon/QuotaGlass/releases/tag/v1.2.4",
          "assets": [
            {
              "name": "QuotaGlass-1.2.4-win-x64.exe",
              "browser_download_url": "https://github.com/jinjaeyeon/QuotaGlass/releases/download/v1.2.4/QuotaGlass-1.2.4-win-x64.exe"
            },
            {
              "name": "QuotaGlass-1.2.4-win-x64.sha256",
              "browser_download_url": "https://github.com/jinjaeyeon/QuotaGlass/releases/download/v1.2.4/QuotaGlass-1.2.4-win-x64.sha256"
            }
          ]
        }
        """;
    var release = AppUpdateService.ParseGitHubRelease(githubReleaseFixture);
    Require(
        release.Version == new Version(1, 2, 4) &&
        release.AssetName == "QuotaGlass-1.2.4-win-x64.exe" &&
        release.ExpectedSha256 is null &&
        release.ChecksumDownloadUrl is not null,
        "QuotaGlass GitHub 릴리즈 파싱");

    var parsedHash = AppUpdateService.ParseChecksumFile(
        $"{executableHash}  QuotaGlass-1.2.4-win-x64.exe",
        release.AssetName);
    Require(parsedHash == executableHash, "QuotaGlass 업데이트 체크섬 파싱");

    const string digestFixture =
        $$"""
        {
          "tag_name": "v1.2.5",
          "assets": [
            {
              "name": "QuotaGlass-1.2.5-win-x64.exe",
              "browser_download_url": "https://github.com/example/QuotaGlass-1.2.5-win-x64.exe",
              "digest": "sha256:{{executableHash}}"
            }
          ]
        }
        """;
    var digestRelease = AppUpdateService.ParseGitHubRelease(digestFixture);
    Require(
        digestRelease.ExpectedSha256 == executableHash &&
        digestRelease.ChecksumDownloadUrl is null,
        "QuotaGlass GitHub digest 파싱");
}

static bool Approximately(double left, double right) =>
    Math.Abs(left - right) < 0.000_001;

static void Require(bool condition, string label)
{
    if (!condition)
    {
        throw new InvalidOperationException($"실패: {label}");
    }
}

static async Task RunClaudeUsageApiClientTests()
{
    var root = Path.Combine(
        Path.GetTempPath(),
        $"QuotaGlass.ClaudeApi.{Guid.NewGuid():N}");
    var credentialsPath = Path.Combine(root, ".claude", ".credentials.json");
    Directory.CreateDirectory(Path.GetDirectoryName(credentialsPath)!);
    var requestUris = new List<string>();
    var handler = new StubHttpMessageHandler(request =>
    {
        requestUris.Add(request.RequestUri?.AbsoluteUri ?? string.Empty);
        if (request.Method == HttpMethod.Post)
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    {
                      "access_token": "refreshed-access-token",
                      "refresh_token": "rotated-refresh-token",
                      "expires_in": 3600,
                      "refresh_token_expires_in": 86400
                    }
                    """,
                    Encoding.UTF8,
                    "application/json")
            };
        }

        var authorization = request.Headers.Authorization;
        Require(
            authorization?.Scheme == "Bearer" &&
            authorization.Parameter == "refreshed-access-token",
            "Claude usage API refresh token 사용");
        Require(
            request.Headers.TryGetValues("anthropic-beta", out var betaHeaders) &&
            betaHeaders.Single() == "oauth-2025-04-20" &&
            request.Headers.UserAgent.ToString().StartsWith(
                "claude-code/2.1.229",
                StringComparison.Ordinal),
            "Claude usage API CLI 호환 헤더");
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """
                {
                  "five_hour": {
                    "utilization": 12.5,
                    "resets_at": "2026-08-18T16:00:00+09:00"
                  },
                  "seven_day": {
                    "utilization": 34.5,
                    "resets_at": "2026-08-21T12:00:00+09:00"
                  }
                }
                """,
                Encoding.UTF8,
                "application/json")
        };
    });

    try
    {
        File.WriteAllText(
            credentialsPath,
            """
            {
              "claudeAiOauth": {
                "accessToken": "expired-access-token",
                "refreshToken": "refresh-token",
                "expiresAt": 1,
                "refreshTokenExpiresAt": 4102444800000
              }
            }
            """);
        using var client = new HttpClient(handler);
        var apiClient = new ClaudeUsageApiClient(client, credentialsPath);
        var meters = await apiClient.FetchAsync(
            "2.1.229",
            CancellationToken.None);
        Require(
            requestUris.Count == 2 &&
            requestUris[0].EndsWith(
                "/v1/oauth/token",
                StringComparison.Ordinal) &&
            requestUris[1].EndsWith(
                "/api/oauth/usage",
                StringComparison.Ordinal),
            "Claude usage API OAuth refresh 후 usage 호출");
        Require(meters.Count == 2, "Claude usage API refresh 응답 meter 개수");
        var savedCredentials = JsonNode.Parse(
            File.ReadAllText(credentialsPath))!;
        Require(
            savedCredentials["claudeAiOauth"]?["accessToken"]?.GetValue<string>() ==
            "refreshed-access-token" &&
            savedCredentials["claudeAiOauth"]?["refreshToken"]?.GetValue<string>() ==
            "rotated-refresh-token",
            "Claude OAuth credential 회전 토큰 저장");
    }
    finally
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

static async Task RunClaudeDesktopCredentialStoreTests()
{
    const string account = "dfc78913-cacb-4fb6-a21b-ca6d093bc3ba";
    const string otherAccount = "db9f117c-9d6b-4af4-8985-fa348f02a2c1";
    var key = $"{ClaudeOAuthConstants.ClientId}:org:https://api.anthropic.com";
    var legacyKey = $"{key}:user:inference";
    var scopedKey = $"acct:{account}|{key}:user:profile user:inference";
    var cache = new JsonObject
    {
        [legacyKey] = new JsonObject { ["token"] = "legacy-token" }
    };
    Require(
        ReadCache(cache, out var ambiguous)?.AccessToken == "legacy-token" && !ambiguous,
        "Claude Desktop legacy inference cache");

    cache.Clear();
    cache[$"acct:invalid|{legacyKey}"] = new JsonObject { ["token"] = "invalid" };
    cache[$"acct:{account}|other-client:org:user:inference"] =
        new JsonObject { ["token"] = "wrong-client" };
    cache[$"acct:{account}|{key}:user:inference_other"] =
        new JsonObject { ["token"] = "wrong-scope" };
    Require(
        ReadCache(cache, out ambiguous) is null && !ambiguous,
        "Claude Desktop rejects malformed accounts, foreign clients, and other scopes");

    cache[scopedKey] = new JsonObject
    {
        ["token"] = "desktop-token",
        ["refreshToken"] = "desktop-refresh"
    };
    var scopedCredentials = ReadCache(cache, out ambiguous);
    Require(
        scopedCredentials?.AccessToken == "desktop-token" &&
        scopedCredentials.RefreshToken == "desktop-refresh" && !ambiguous,
        "Claude Desktop account-scoped inference cache");

    cache[$"acct:{otherAccount}|{legacyKey}"] = new JsonObject { ["token"] = "other-token" };
    Require(
        ReadCache(cache, out ambiguous) is null && ambiguous,
        "Claude Desktop does not select between different cached accounts");

    var appData = Environment.GetFolderPath(
        Environment.SpecialFolder.ApplicationData);
    var configPath = Path.Combine(appData, "Claude", "config.json");
    var localStatePath = Path.Combine(appData, "Claude", "Local State");
    if (!File.Exists(configPath) || !File.Exists(localStatePath))
    {
        return;
    }

    var store = new ClaudeDesktopCredentialStore(
        configPath,
        localStatePath);
    var credentials = await store.ReadAsync(CancellationToken.None);
    Require(
        credentials is not null &&
        !string.IsNullOrWhiteSpace(credentials.AccessToken) &&
        !string.IsNullOrWhiteSpace(credentials.RefreshToken),
        "Claude Desktop safeStorage 인증 해석");

    static ClaudeOAuthCredentials? ReadCache(JsonObject cache, out bool ambiguous) =>
        ClaudeDesktopCredentialStore.FindCredentials(
            Encoding.UTF8.GetBytes(cache.ToJsonString()),
            out ambiguous);
}

static async Task RunClaudeCredentialFallbackTests()
{
    var authorizationTokens = new List<string>();
    var handler = new StubHttpMessageHandler(request =>
    {
        authorizationTokens.Add(
            request.Headers.Authorization?.Parameter ?? string.Empty);
        if (authorizationTokens.Count == 1)
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """
                {
                  "five_hour": { "utilization": 10, "resets_at": "2026-08-18T16:00:00Z" },
                  "seven_day": { "utilization": 20, "resets_at": "2026-08-21T12:00:00Z" }
                }
                """,
                Encoding.UTF8,
                "application/json")
        };
    });

    using var client = new HttpClient(handler);
    var expiration = DateTimeOffset.UtcNow
        .AddHours(1)
        .ToUnixTimeMilliseconds();
    var apiClient = new ClaudeUsageApiClient(
        client,
        [
            new FixedClaudeCredentialStore(
                "desktop-access-token",
                expiration),
            new FixedClaudeCredentialStore(
                "cli-access-token",
                expiration)
        ]);
    var meters = await apiClient.FetchAsync(
        "2.1.229",
        CancellationToken.None);
    Require(
        authorizationTokens.SequenceEqual(
            ["desktop-access-token", "cli-access-token"]),
        "Claude Desktop API 후 CLI API fallback 순서");
    Require(meters.Count == 2, "Claude credential fallback meter 개수");
}

sealed class FixedClaudeCredentialStore(
    string accessToken,
    long expiresAt) : IClaudeCredentialStore
{
    public Task<ClaudeOAuthCredentials?> ReadAsync(
        CancellationToken cancellationToken) =>
        Task.FromResult<ClaudeOAuthCredentials?>(
            new ClaudeOAuthCredentials(accessToken, null, expiresAt, 0));

    public Task<ClaudeOAuthCredentials?> SaveRefreshedAsync(
        ClaudeOAuthCredentials previous,
        ClaudeOAuthCredentials updated,
        CancellationToken cancellationToken) =>
        Task.FromResult<ClaudeOAuthCredentials?>(updated);
}

sealed class StubHttpMessageHandler(
    Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken) =>
        Task.FromResult(handler(request));
}
