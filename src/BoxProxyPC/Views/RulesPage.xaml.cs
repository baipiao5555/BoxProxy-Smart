using System.Windows;
using System.Windows.Controls;
using BoxProxyPC.Services;

namespace BoxProxyPC.Views;

public partial class RulesPage : UserControl, IRefreshablePage
{
    public MainWindow Host { get; set; }
    private List<RuleInfo> _rules = new();
    private List<ProviderInfo> _providers = new();
    private bool _modeLoading;

    public RulesPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { if (Host != null) _ = RefreshAsync(); };
    }

    public async Task RefreshAsync()
    {
        if (Host == null) return;
        if (!AppServices.Kernel.IsRunning)
        {
            TxtRulesStatus.Text = "内核未运行，无法读取规则。";
            RuleItems.ItemsSource = null;
            return;
        }
        try
        {
            var tRules = AppServices.Api.GetRulesAsync();
            var tProviders = AppServices.Api.GetRuleProvidersAsync();
            var tMode = AppServices.Api.GetModeAsync();
            await Task.WhenAll(tRules, tProviders, tMode);
            _rules = tRules.Result;
            _providers = tProviders.Result;
            string mode = tMode.Result.ToLowerInvariant();
            _modeLoading = true;
            RbRule.IsChecked = mode == "rule";
            RbGlobal.IsChecked = mode == "global";
            RbDirect.IsChecked = mode == "direct";
            _modeLoading = false;
            string modeLabel = mode == "rule" ? "规则模式 Rule" : mode == "global" ? "全局模式 Global" : "直连模式 Direct";
            TxtRulesStatus.Text = $"共 {_rules.Count} 条规则 · 规则集 {_providers.Count} 个（合计 {_providers.Sum(p => p.RuleCount)} 条规则条目）· 当前 {modeLabel}";
            ApplyFilter();
        }
        catch (Exception ex)
        {
            TxtRulesStatus.Text = "读取规则失败：" + ex.Message;
        }
    }

    private void ApplyFilter()
    {
        string f = (TxtRuleSearch.Text ?? "").Trim();
        RuleItems.ItemsSource = f.Length == 0
            ? _rules
            : _rules.Where(r => r.Type.Contains(f, StringComparison.OrdinalIgnoreCase) || r.Payload.Contains(f, StringComparison.OrdinalIgnoreCase) || r.Proxy.Contains(f, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private async void OnModeChecked(object sender, RoutedEventArgs e)
    {
        if (_modeLoading || Host == null || !AppServices.Kernel.IsRunning) return;
        if (sender is not RadioButton rb || rb.Tag is not string mode) return;
        try
        {
            await AppServices.Api.SetModeAsync(mode);
            string label = mode == "rule" ? "规则模式" : mode == "global" ? "全局模式" : "直连模式";
            Host.ShowToast("出站模式已切换为：" + label);
            AppLog.Write("出站模式切换为 " + mode);
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Host.ShowToast("切换模式失败：" + ex.Message, 4500);
            await RefreshAsync();
        }
    }

    public void OnThemeChanged() { }
}
