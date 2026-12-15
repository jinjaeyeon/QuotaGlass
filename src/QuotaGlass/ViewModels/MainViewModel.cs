using System.Collections.ObjectModel;
using System.Windows.Threading;
using QuotaGlass.Models;
using QuotaGlass.Services;

namespace QuotaGlass.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private UsageRefreshService _refreshService;
    private readonly ManagedCliInstaller _managedCliInstaller = new();
    private readonly DispatcherTimer _refreshTimer;
    private readonly Dictionary<string, int> _providerOrder = new(
        StringComparer.Ordinal);
    private readonly HashSet<string> _collapsedProviderIds;
    private readonly HashSet<string> _taskbarWidgetProviderIds;
    private CancellationTokenSource? _refreshCancellation;
    private bool _isRefreshing;
    private string _updateSummary = "불러오는 중…";
    private bool _showDetails = true;
    private bool _showTimeMarkers = TaskbarWidgetSettingsStore.LoadTimeMarkersEnabled();

    public MainViewModel()
    {
        _collapsedProviderIds = CollapsedProviderStore.Load();
        _taskbarWidgetProviderIds = TaskbarWidgetProviderStore.LoadOrDefault();
        _refreshService = new UsageRefreshService([]);
        ReloadProviders();

        RefreshCommand = new AsyncRelayCommand(
            RefreshAsync,
            () => !IsRefreshing);

        _refreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(5)
        };
        _refreshTimer.Tick += OnRefreshTimerTick;
        _refreshTimer.Start();
    }

    public ObservableCollection<ProviderUsageViewModel> Providers { get; } = [];
    public ObservableCollection<ProviderUsageViewModel> VisibleProviders { get; } = [];
    public ObservableCollection<ProviderUsageViewModel> CollapsedProviders { get; } = [];
    public ObservableCollection<ManagedCliOptionViewModel> ManagedCliOptions { get; } = [];

    public AsyncRelayCommand RefreshCommand { get; }
    public event EventHandler? ProvidersUpdated;

    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set
        {
            if (SetProperty(ref _isRefreshing, value))
            {
                RaisePropertyChanged(nameof(RefreshGlyph));
            }
        }
    }

    public string RefreshGlyph => IsRefreshing ? "…" : "↻";

    public string UpdateSummary
    {
        get => _updateSummary;
        private set => SetProperty(ref _updateSummary, value);
    }

    public bool ShowDetails
    {
        get => _showDetails;
        set => SetProperty(ref _showDetails, value);
    }

    public bool ShowTimeMarkers
    {
        get => _showTimeMarkers;
        set
        {
            if (SetProperty(ref _showTimeMarkers, value))
            {
                TaskbarWidgetSettingsStore.SaveTimeMarkersEnabled(value);
            }
        }
    }

    public void CollapseProvider(string providerId)
    {
        if (_collapsedProviderIds.Add(providerId))
        {
            CollapsedProviderStore.Save(_collapsedProviderIds);
            UpdateProviderVisibility();
        }
    }

    public void ExpandProvider(string providerId)
    {
        if (_collapsedProviderIds.Remove(providerId))
        {
            var wasExcluded = !_taskbarWidgetProviderIds.Contains(providerId);
            CollapsedProviderStore.Save(_collapsedProviderIds);
            UpdateProviderVisibility();
            if (wasExcluded)
            {
                _ = RefreshAsync();
            }
        }
    }

    public void SetTaskbarWidgetProviderVisibility(
        string providerId,
        bool isVisible)
    {
        var wasExcluded = !ShouldRefreshProvider(
            providerId,
            _collapsedProviderIds,
            _taskbarWidgetProviderIds);
        if (isVisible)
        {
            _taskbarWidgetProviderIds.Add(providerId);
        }
        else
        {
            _taskbarWidgetProviderIds.Remove(providerId);
        }

        if (wasExcluded && isVisible)
        {
            _ = RefreshAsync();
        }
    }

    public async Task RefreshAsync()
    {
        _refreshCancellation?.Cancel();
        _refreshCancellation?.Dispose();
        _refreshCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        IsRefreshing = true;
        UpdateSummary = "사용량 갱신 중…";

        try
        {
            var refreshedProviderCount = 0;
            var refreshableProviderCount = _refreshService.CountProviders(
                ShouldRefreshProvider);
            await foreach (var result in _refreshService.RefreshAsCompletedAsync(
                               ShouldRefreshProvider,
                               _refreshCancellation.Token))
            {
                _providerOrder[result.Snapshot.Provider] = result.ProviderIndex;
                ApplySnapshot(
                    result.Snapshot,
                    result.ProviderIndex,
                    DateTimeOffset.Now);

                refreshedProviderCount++;
                ProvidersUpdated?.Invoke(this, EventArgs.Empty);
                UpdateSummary =
                    $"사용량 갱신 중… {refreshedProviderCount}/{refreshableProviderCount}";
            }

            ScheduleNextRefresh(DateTimeOffset.Now);
            UpdateSummary = Providers.Count == 0
                ? "지원하는 AI 에이전트를 찾지 못했습니다"
                : $"방금 갱신 · 설치된 에이전트 {Providers.Count}개 · 다음 자동 갱신 5분";
        }
        catch (OperationCanceledException)
        {
            UpdateSummary = "갱신 시간이 초과되었습니다";
        }
        catch (Exception exception)
        {
            UpdateSummary = $"갱신 실패 · {exception.Message}";
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    private void ReloadProviders()
    {
        var installations = new AgentInstallationDetector().Detect();
        _refreshService = new UsageRefreshService(
            UsageProviderFactory.CreateProviders(installations));
        Providers.Clear();
        VisibleProviders.Clear();
        CollapsedProviders.Clear();
        var now = DateTimeOffset.Now;
        for (var index = 0; index < installations.Count; index++)
        {
            var installation = installations[index];
            _providerOrder[installation.ProviderId] = index;
            Providers.Add(new ProviderUsageViewModel(
                new UsageSnapshot(
                    installation.ProviderId,
                    installation.DisplayName,
                    installation.IconText,
                    installation.AccountLabel,
                    [],
                    now,
                    "갱신 대기",
                    UsageSnapshotState.AdapterPending,
                    ShouldRefreshProvider(installation.ProviderId)
                        ? "사용량 확인 중…"
                        : "메인 창과 위젯에서 숨겨져 갱신하지 않음"),
                now,
                RedeemResetCreditAsync));
        }
        UpdateProviderVisibility();
        ReloadManagedCliOptions(installations);
    }

    /// <summary>
    /// 리셋 티켓을 사용한다. 되돌릴 수 없으므로 반드시 사용자 확인을 거친다.
    /// 어떤 티켓을 쓸지는 provider가 정한 대상(가장 빨리 만료되는 티켓)이다.
    /// </summary>
    private async Task RedeemResetCreditAsync(
        ProviderUsageViewModel provider)
    {
        var option = provider.RedeemOption;
        var redeemer = _refreshService
            .FindProvider<IResetCreditRedeemer>(provider.Provider);
        if (option is null || redeemer is null || !option.UsableNow)
        {
            return;
        }

        var confirmation = System.Windows.MessageBox.Show(
            $"{provider.DisplayName}의 {ProviderUsageViewModel.DescribeKind(option)} " +
            "티켓을 지금 사용할까요?\n\n" +
            $"· 사용할 티켓 만료: {ProviderUsageViewModel.FormatExpiry(option)}\n" +
            $"· 이 종류의 남은 티켓: {option.ResetsLeft}장\n" +
            "· 가장 빨리 만료되는 티켓부터 사용합니다.\n\n" +
            "사용하면 되돌릴 수 없습니다.",
            "리셋 티켓 사용",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning,
            System.Windows.MessageBoxResult.No);
        if (confirmation != System.Windows.MessageBoxResult.Yes)
        {
            return;
        }

        // 클릭 한 번당 요청 ID 하나. 같은 ID로 재시도해도 중복 사용되지 않는다.
        var requestId = Guid.NewGuid().ToString("N");
        UpdateSummary = "리셋 티켓 사용 중…";
        ResetRedeemResult result;
        try
        {
            using var timeout = new CancellationTokenSource(
                TimeSpan.FromSeconds(30));
            result = await redeemer.RedeemResetCreditAsync(
                option,
                requestId,
                timeout.Token);
        }
        catch (Exception exception)
        {
            result = new ResetRedeemResult(
                false,
                "리셋 티켓 사용 결과를 확인하지 못했습니다. 사용되었을 수 있으니 " +
                $"새로고침 후 확인해 주세요. ({exception.Message})");
        }

        System.Windows.MessageBox.Show(
            result.Message,
            "리셋 티켓 사용",
            System.Windows.MessageBoxButton.OK,
            result.Succeeded
                ? System.Windows.MessageBoxImage.Information
                : System.Windows.MessageBoxImage.Warning);
        await RefreshAsync();
    }

    private Task ReloadProvidersAndRefreshAsync()
    {
        ReloadProviders();
        return RefreshAsync();
    }

    private void ReloadManagedCliOptions(
        IReadOnlyList<AgentInstallation> installations)
    {
        ManagedCliOptions.Clear();
        foreach (var definition in ManagedCliCatalog.All)
        {
            var managedPath = ManagedCliStore.FindExecutable(
                definition.ProviderId);
            var installation = installations.FirstOrDefault(candidate =>
                candidate.ProviderId == definition.ProviderId);
            var hasSystemCli = installation?.ExecutablePath is not null &&
                               !string.Equals(
                                   installation.ExecutablePath,
                                   managedPath,
                                   StringComparison.OrdinalIgnoreCase);
            if (hasSystemCli)
            {
                continue;
            }

            ManagedCliOptions.Add(
                new ManagedCliOptionViewModel(
                    definition,
                    _managedCliInstaller,
                    managedPath,
                    ReloadProvidersAndRefreshAsync));
        }
    }

    public void Dispose()
    {
        _refreshTimer.Stop();
        _refreshTimer.Tick -= OnRefreshTimerTick;
        _refreshCancellation?.Cancel();
        _refreshCancellation?.Dispose();
    }

    private async void OnRefreshTimerTick(object? sender, EventArgs e) =>
        await RefreshAsync();

    private void ApplySnapshot(
        Models.UsageSnapshot snapshot,
        int providerIndex,
        DateTimeOffset now)
    {
        var existingProvider = Providers.FirstOrDefault(provider =>
            provider.Provider == snapshot.Provider);
        snapshot = PreserveLastUsage(
            snapshot,
            existingProvider?.Snapshot);
        var updatedProvider = new ProviderUsageViewModel(
            snapshot,
            now,
            RedeemResetCreditAsync);

        for (var index = 0; index < Providers.Count; index++)
        {
            if (Providers[index].Provider == snapshot.Provider)
            {
                Providers[index] = updatedProvider;
                UpdateProviderVisibility();
                return;
            }
        }

        var insertionIndex = 0;
        while (insertionIndex < Providers.Count
               && _providerOrder.TryGetValue(
                   Providers[insertionIndex].Provider,
                   out var existingProviderIndex)
               && existingProviderIndex < providerIndex)
        {
            insertionIndex++;
        }

        Providers.Insert(insertionIndex, updatedProvider);
        UpdateProviderVisibility();
    }

    internal static UsageSnapshot PreserveLastUsage(
        UsageSnapshot incoming,
        UsageSnapshot? previous)
    {
        if (previous is null ||
            previous.Meters.Count == 0 ||
            incoming.Meters.Count > 0 ||
            incoming.State == UsageSnapshotState.Available)
        {
            return incoming;
        }

        var status = string.IsNullOrWhiteSpace(incoming.StatusMessage)
            ? "일시적인 갱신 실패 · 마지막 정상값 표시"
            : $"{incoming.StatusMessage} · 마지막 정상값 표시";
        return incoming with
        {
            AccountLabel = previous.AccountLabel,
            Meters = previous.Meters,
            ObservedAt = previous.ObservedAt,
            Source = previous.Source,
            StatusMessage = status,
            ResetCredits = previous.ResetCredits
        };
    }

    private void UpdateProviderVisibility()
    {
        ReplaceContents(
            VisibleProviders,
            Providers.Where(provider =>
                !_collapsedProviderIds.Contains(provider.Provider)));
        ReplaceContents(
            CollapsedProviders,
            Providers.Where(provider =>
                _collapsedProviderIds.Contains(provider.Provider)));
    }

    private static void ReplaceContents(
        ObservableCollection<ProviderUsageViewModel> destination,
        IEnumerable<ProviderUsageViewModel> source)
    {
        destination.Clear();
        foreach (var provider in source)
        {
            destination.Add(provider);
        }
    }

    private void ScheduleNextRefresh(DateTimeOffset now)
    {
        var nearestReset = Providers
            .Where(provider => ShouldRefreshProvider(provider.Provider))
            .SelectMany(provider => provider.Meters)
            .Where(meter => !meter.IsReset && meter.ResetsAt > now)
            .Select(meter => (DateTimeOffset?)meter.ResetsAt)
            .Min();
        var interval = TimeSpan.FromMinutes(5);

        if (nearestReset is { } reset)
        {
            var untilReset = reset - now + TimeSpan.FromSeconds(2);
            if (untilReset < interval)
            {
                interval = untilReset;
            }
        }

        _refreshTimer.Interval = interval < TimeSpan.FromSeconds(10)
            ? TimeSpan.FromSeconds(10)
            : interval;
    }

    private bool ShouldRefreshProvider(string providerId) =>
        ShouldRefreshProvider(
            providerId,
            _collapsedProviderIds,
            _taskbarWidgetProviderIds);

    internal static bool ShouldRefreshProvider(
        string providerId,
        IReadOnlySet<string> collapsedProviderIds,
        IReadOnlySet<string> taskbarWidgetProviderIds) =>
        !collapsedProviderIds.Contains(providerId) ||
        taskbarWidgetProviderIds.Contains(providerId);
}
