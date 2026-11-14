using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using AIShikikan.Core.Services.Llm;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AIShikikan.Gui.ViewModels;

/// <summary>设置页模型条目: 展示模型名 + 启用开关, 变更即持久化。</summary>
public partial class ModelItem : ObservableObject
{
    private readonly LlmSettings _settings;
    private readonly ProviderConfig _provider;
    private readonly Action _onChanged;

    /// <summary>模型管理里可选的思考等级档位。必须包含 <see cref="ThinkingLevel.Auto"/>:
    /// <c>ProviderConfig.GetMaxThinking</c> 在模型未配置 <c>model_max_thinking</c> 时返回 Auto,
    /// 若列表里没有它, ComboBox 的 SelectedItem 找不到匹配项, 该行会显示空白。</summary>
    public static IReadOnlyList<ThinkingLevel> LevelOptions { get; } =
        [ThinkingLevel.Auto, ThinkingLevel.Low, ThinkingLevel.Medium, ThinkingLevel.High, ThinkingLevel.XHigh, ThinkingLevel.Max];

    public ModelItem(LlmSettings settings, ProviderConfig provider, string id, Action onChanged)
    {
        _settings = settings;
        _provider = provider;
        _onChanged = onChanged;
        Id = id;
        _isEnabled = provider.EnabledModels.Contains(id, StringComparer.OrdinalIgnoreCase);
        // 直接写 backing field, 避免构造时触发持久化
        _maxThinking = provider.GetMaxThinking(id);
        var contextTokens = provider.GetContextTokens(id);
        _appliedContextTokens = contextTokens;
        _contextTokensText = contextTokens?.ToString() ?? string.Empty;
    }

    public string Id { get; }

    /// <summary>该模型配置的最大思考等级。</summary>
    [ObservableProperty]
    private ThinkingLevel _maxThinking;

    partial void OnMaxThinkingChanged(ThinkingLevel value)
    {
        _provider.ModelMaxThinking[Id] = ThinkingLevels.ToConfigString(value);
        ProviderSettingsService.Save(_settings);
        _onChanged();
    }

    /// <summary>该模型手动配置的上下文窗口大小(token 数字文本; 留空表示跟随模型档案)。</summary>
    [ObservableProperty]
    private string _contextTokensText = string.Empty;

    /// <summary>已落盘的上下文窗口值(null = 跟随模型档案); 非法输入时据此回滚输入框显示。</summary>
    private long? _appliedContextTokens;

    /// <summary>程序化回滚输入框时抑制二次落盘。</summary>
    private bool _revertingContextTokens;

    partial void OnContextTokensTextChanged(string value)
    {
        var text = value.Trim();
        if (text.Length == 0)
        {
            _provider.ModelContextTokens.Remove(Id);
            _appliedContextTokens = null;
        }
        else if (!long.TryParse(text, out var tokens) || tokens <= 0)
        {
            // 仅接受正整数。原先非法输入直接 return, 输入框会留下未落盘的文本 ——
            // 界面显示与实际配置不一致, 用户无从得知改动被丢弃。
            // 改为回滚到上一个合法值: 不必新增提示文案, 看到的仍是生效中的那份值。
            RevertContextTokensText();
            return;
        }
        else
        {
            _provider.ModelContextTokens[Id] = tokens;
            _appliedContextTokens = tokens;
        }

        if (_revertingContextTokens) return;

        ProviderSettingsService.Save(_settings);
        _onChanged();
    }

    /// <summary>把输入框回滚到上一个已落盘的合法值(空 = 跟随模型档案)。</summary>
    private void RevertContextTokensText()
    {
        var last = _appliedContextTokens?.ToString() ?? string.Empty;
        if (string.Equals(ContextTokensText, last, StringComparison.Ordinal)) return;

        _revertingContextTokens = true;
        try
        {
            // 双向绑定把新值推回 TextBox; 该赋值本身合法, 不会再次触发回滚
            ContextTokensText = last;
        }
        finally
        {
            _revertingContextTokens = false;
        }
    }

    [ObservableProperty]
    private bool _isEnabled;

    partial void OnIsEnabledChanged(bool value)
    {
        if (value)
        {
            if (!_provider.EnabledModels.Contains(Id, StringComparer.OrdinalIgnoreCase))
            {
                _provider.EnabledModels.Add(Id);
            }
        }
        else
        {
            _provider.EnabledModels.RemoveAll(m => string.Equals(m, Id, StringComparison.OrdinalIgnoreCase));
        }

        if (string.Equals(_provider.DefaultModel, Id, StringComparison.OrdinalIgnoreCase) && !value)
        {
            _provider.DefaultModel = _provider.EnabledModels.FirstOrDefault() ?? string.Empty;
        }

        ProviderSettingsService.Save(_settings);
        _onChanged();
    }
}

public partial class SettingsPageViewModel
{
    // 提供商管理
    // 实际值由构造函数调用的 InitProviders 赋值; 分区拆分后构造函数不再直接写本字段,
    // 用 null! 只是让编译器的非空字段检查接受这件事(字段在首次使用前必然已赋值)。
    [ObservableProperty]
    private LlmSettings _llmSettings = null!;

    /// <summary>提供商列表(可观察集合, 增删即时刷新 UI)。</summary>
    public ObservableCollection<ProviderConfig> ProviderItems { get; } = [];

    [ObservableProperty]
    private ProviderConfig? _selectedProvider;

    [ObservableProperty]
    private string _newProviderName = string.Empty;

    [ObservableProperty]
    private string _newProviderBaseUrl = string.Empty;

    [ObservableProperty]
    private string _newProviderApiKey = string.Empty;

    [ObservableProperty]
    private string _newProviderCustomModel = string.Empty;

    [ObservableProperty]
    private int _newProviderModelSourceIndex;

    [ObservableProperty]
    private string _newProviderModelError = string.Empty;

    [ObservableProperty]
    private bool _isFetchingNewProviderModels;

    public IReadOnlyList<string> NewProviderModelSourceOptions { get; } = ["自定义模型", "从 API 获取"];

    public IReadOnlyList<string> NewProviderFetchedModels { get; private set; } = [];

    [ObservableProperty]
    private int _newProviderKindIndex;

    public IReadOnlyList<string> ProviderKindOptions { get; } = ["OpenAI 兼容", "Anthropic"];

    // 模型管理
    public ObservableCollection<ModelItem> ModelItems { get; } = [];

    /// <summary>从 API 拉取到的候选模型, 尚未加入该 Provider 的配置。
    /// 拉取只填这里, 由用户挑选后再 <see cref="AddDetectedModelCommand"/>。</summary>
    public ObservableCollection<string> DetectedModels { get; } = [];

    /// <summary>候选列表中当前选中的模型。</summary>
    [ObservableProperty]
    private string? _selectedDetectedModel;

    /// <summary>手动添加模型时输入的模型 id。</summary>
    [ObservableProperty]
    private string _newModelId = string.Empty;

    [ObservableProperty]
    private bool _isFetchingModels;

    [ObservableProperty]
    private string _modelFetchError = string.Empty;

    /// <summary>候选模型是否可添加(已选且未被当前 Provider 配置过)。</summary>
    public bool CanAddDetectedModel =>
        SelectedProvider is not null
        && !string.IsNullOrWhiteSpace(SelectedDetectedModel)
        && !SelectedProvider.EnabledModels.Contains(SelectedDetectedModel, StringComparer.OrdinalIgnoreCase);

    /// <summary>手动添加按钮是否可用。</summary>
    public bool CanAddManualModel =>
        SelectedProvider is not null && !string.IsNullOrWhiteSpace(NewModelId);

    partial void OnSelectedDetectedModelChanged(string? value) =>
        OnPropertyChanged(nameof(CanAddDetectedModel));

    partial void OnNewModelIdChanged(string value) =>
        OnPropertyChanged(nameof(CanAddManualModel));

    [ObservableProperty]
    private ModelItem? _selectedDefaultModelItem;

    /// <summary>加载提供商配置并填充列表(构造函数中调用)。</summary>
    private void InitProviders()
    {
        LlmSettings = AppShell.Instance.Runtime.Llm.Settings;
        foreach (var p in LlmSettings.Providers)
        {
            ProviderItems.Add(p);
        }

        SyncDefaultModelSelection();
    }

    // 提供商管理
    [RelayCommand]
    private void AddProvider()
    {
        if (string.IsNullOrWhiteSpace(NewProviderName)) return;

        var name = NewProviderName.Trim();
        var id = name.ToLowerInvariant().Replace(" ", "-");
        var kind = NewProviderKindIndex == 0 ? ProviderKind.OpenAi : ProviderKind.Anthropic;
        var defaultModel = NewProviderModelSourceIndex == 0
            ? NewProviderCustomModel.Trim()
            : (NewProviderFetchedModels.FirstOrDefault() ?? string.Empty);
        var provider = new ProviderConfig
        {
            Id = id,
            Name = name,
            Kind = kind,
            BaseUrl = NewProviderBaseUrl.Trim(),
            ApiKey = NewProviderApiKey.Trim(),
            DefaultModel = defaultModel
        };

        if (provider.EnabledModels.Count == 0 && !string.IsNullOrWhiteSpace(provider.DefaultModel))
        {
            provider.EnabledModels.Add(provider.DefaultModel);
        }

        LlmSettings.Providers.Add(provider);
        ProviderItems.Add(provider);
        ProviderSettingsService.Save(LlmSettings);
        AppShell.Instance.NotifyDataChanged();
        SelectedProvider = provider;

        NewProviderName = string.Empty;
        NewProviderBaseUrl = string.Empty;
        NewProviderApiKey = string.Empty;
        NewProviderCustomModel = string.Empty;
        NewProviderModelSourceIndex = 0;
        NewProviderFetchedModels = [];
        NewProviderModelError = string.Empty;
        NewProviderKindIndex = 0;
    }

    [RelayCommand]
    private void RemoveProvider(ProviderConfig provider)
    {
        if (string.Equals(LlmSettings.ActiveProviderId, provider.Id, StringComparison.OrdinalIgnoreCase))
        {
            // 删除的是默认 Provider: 清空标记, 避免指向不存在的 Provider
            LlmSettings.ActiveProviderId = string.Empty;
            LlmSettings.ActiveModel = null;
        }

        LlmSettings.Providers.Remove(provider);
        ProviderItems.Remove(provider);
        SelectedProvider = null;
        ProviderSettingsService.Save(LlmSettings);
        AppShell.Instance.NotifyDataChanged();
    }

    // 模型管理
    partial void OnNewProviderModelSourceIndexChanged(int value)
    {
        NewProviderCustomModel = string.Empty;
        NewProviderFetchedModels = [];
        NewProviderModelError = string.Empty;
        if (value == 1)
        {
            FetchNewProviderModelsCommand.Execute(null);
        }
    }

    [RelayCommand]
    private async Task FetchNewProviderModels()
    {
        if (string.IsNullOrWhiteSpace(NewProviderBaseUrl) || string.IsNullOrWhiteSpace(NewProviderApiKey))
        {
            NewProviderModelError = "请先填写基础 URL 和 API Key";
            return;
        }

        IsFetchingNewProviderModels = true;
        NewProviderModelError = string.Empty;
        try
        {
            var kind = NewProviderKindIndex == 0 ? ProviderKind.OpenAi : ProviderKind.Anthropic;
            var tempProvider = new ProviderConfig
            {
                Kind = kind,
                BaseUrl = NewProviderBaseUrl.Trim(),
                ApiKey = NewProviderApiKey.Trim()
            };
            NewProviderFetchedModels = (await ModelListService.FetchModelsAsync(tempProvider)).ToList();
            if (NewProviderFetchedModels.Count == 0)
            {
                NewProviderModelError = "未获取到任何模型";
            }
        }
        catch (Exception ex)
        {
            NewProviderModelError = $"{ex.GetType().Name}: {ex.Message}";
        }
        finally
        {
            IsFetchingNewProviderModels = false;
        }
    }

    [RelayCommand]
    private async Task FetchModels()
    {
        if (SelectedProvider is null || IsFetchingModels) return;

        IsFetchingModels = true;
        ModelFetchError = string.Empty;
        try
        {
            // 只拉取候选列表, 不直接改 EnabledModels —— 让用户逐个挑选要添加的模型。
            // 原实现在这里直接把 API 返回的全部模型写进 EnabledModels, 用户既无法选择,
            // 也会把与本项目无关的模型(嵌入/重排/过期型号)一并带进配置。
            DetectedModels.Clear();
            var models = await ModelListService.FetchModelsAsync(SelectedProvider);
            foreach (var m in models)
            {
                DetectedModels.Add(m);
            }

            if (DetectedModels.Count == 0)
            {
                ModelFetchError = "未获取到任何模型";
            }

            if (string.IsNullOrWhiteSpace(SelectedProvider.DefaultModel) ||
                !SelectedProvider.EnabledModels.Contains(SelectedProvider.DefaultModel, StringComparer.OrdinalIgnoreCase))
            {
                SelectedProvider.DefaultModel = SelectedProvider.EnabledModels.FirstOrDefault() ?? SelectedProvider.DefaultModel;
            }

            ProviderSettingsService.Save(LlmSettings);
            AppShell.Instance.NotifyDataChanged();
            OnSelectedProviderChanged(SelectedProvider);
            SyncDefaultModelSelection();
        }
        catch (Exception ex)
        {
            ModelFetchError = $"{ex.GetType().Name}: {ex.Message}";
        }
        finally
        {
            IsFetchingModels = false;
        }
    }

    [RelayCommand]
    private void EnableAllModels()
    {
        if (SelectedProvider is null) return;
        foreach (var item in ModelItems.Where(i => !i.IsEnabled))
        {
            item.IsEnabled = true;
        }
    }

    [RelayCommand]
    private void DisableAllModels()
    {
        if (SelectedProvider is null) return;
        foreach (var item in ModelItems.Where(i => i.IsEnabled))
        {
            item.IsEnabled = false;
        }
    }

    /// <summary>把选中的候选模型加入该 Provider 的已配置列表。</summary>
    [RelayCommand]
    private void AddDetectedModel(string? modelId)
    {
        if (SelectedProvider is null || string.IsNullOrWhiteSpace(modelId)) return;

        var id = modelId.Trim();
        if (SelectedProvider.EnabledModels.Contains(id, StringComparer.OrdinalIgnoreCase))
        {
            return; // 已添加过, 不重复
        }

        SelectedProvider.EnabledModels.Add(id);
        ProviderSettingsService.Save(LlmSettings);
        AppShell.Instance.NotifyDataChanged();
        OnSelectedProviderChanged(SelectedProvider);
        SelectedDetectedModel = null;
    }

    /// <summary>把全部候选模型一次性加入(不想逐个挑时的快捷方式)。</summary>
    [RelayCommand]
    private void AddAllDetectedModels()
    {
        if (SelectedProvider is null || DetectedModels.Count == 0) return;

        foreach (var id in DetectedModels.ToList())
        {
            if (!SelectedProvider.EnabledModels.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                SelectedProvider.EnabledModels.Add(id);
            }
        }

        ProviderSettingsService.Save(LlmSettings);
        AppShell.Instance.NotifyDataChanged();
        OnSelectedProviderChanged(SelectedProvider);
    }

    /// <summary>手动添加一个模型(API 列表里没有的型号)。</summary>
    [RelayCommand]
    private void AddManualModel()
    {
        if (SelectedProvider is null || string.IsNullOrWhiteSpace(NewModelId)) return;

        var id = NewModelId.Trim();
        if (SelectedProvider.EnabledModels.Contains(id, StringComparer.OrdinalIgnoreCase))
        {
            ModelFetchError = $"模型已存在: {id}";
            return;
        }

        SelectedProvider.EnabledModels.Add(id);
        NewModelId = string.Empty;
        ModelFetchError = string.Empty;
        ProviderSettingsService.Save(LlmSettings);
        AppShell.Instance.NotifyDataChanged();
        OnSelectedProviderChanged(SelectedProvider);
    }

    /// <summary>从该 Provider 移除一个已配置模型(同时清掉它的上下文窗口/思考等级配置)。</summary>
    [RelayCommand]
    private void RemoveModel(ModelItem? item)
    {
        if (SelectedProvider is null || item is null) return;

        SelectedProvider.EnabledModels.RemoveAll(
            m => string.Equals(m, item.Id, StringComparison.OrdinalIgnoreCase));
        // 连带清理该模型的专属配置, 否则 ModelMaxThinking/ModelContextTokens 会变成
        // 永远读不到的死条目, 之后重新添加同名模型还会继承到已被用户遗忘的旧值
        SelectedProvider.ModelMaxThinking.Remove(item.Id);
        SelectedProvider.ModelContextTokens.Remove(item.Id);

        // 默认模型指向被删模型时, 顺延到剩下的第一个
        if (string.Equals(SelectedProvider.DefaultModel, item.Id, StringComparison.OrdinalIgnoreCase))
        {
            SelectedProvider.DefaultModel = SelectedProvider.EnabledModels.FirstOrDefault() ?? string.Empty;
        }

        ProviderSettingsService.Save(LlmSettings);
        AppShell.Instance.NotifyDataChanged();
        OnSelectedProviderChanged(SelectedProvider);
    }

    partial void OnSelectedProviderChanged(ProviderConfig? value)
    {
        ModelItems.Clear();
        ModelFetchError = string.Empty;
        // 候选列表属于上一个 Provider, 换 Provider 必须清掉, 否则会出现"把 A 的模型加进 B"
        DetectedModels.Clear();
        SelectedDetectedModel = null;
        OnPropertyChanged(nameof(CanAddDetectedModel));

        if (value is null)
        {
            SelectedDefaultModelItem = null;
            OnPropertyChanged(nameof(CanAddManualModel));
            return;
        }

        foreach (var id in value.EnabledModels)
        {
            ModelItems.Add(new ModelItem(LlmSettings, value, id, OnModelConfigChanged));
        }

        OnPropertyChanged(nameof(CanAddManualModel));
        SyncDefaultModelSelection();
    }

    partial void OnSelectedDefaultModelItemChanged(ModelItem? value)
    {
        if (SelectedProvider is null || value is null) return;
        if (string.Equals(SelectedProvider.DefaultModel, value.Id, StringComparison.OrdinalIgnoreCase)) return;

        SelectedProvider.DefaultModel = value.Id;
        ProviderSettingsService.Save(LlmSettings);
        AppShell.Instance.NotifyDataChanged();
    }

    private void OnModelConfigChanged()
    {
        SyncDefaultModelSelection();
        AppShell.Instance.NotifyDataChanged();
    }

    private void SyncDefaultModelSelection()
    {
        if (SelectedProvider is null) return;
        SelectedDefaultModelItem = ModelItems.FirstOrDefault(m =>
            string.Equals(m.Id, SelectedProvider.DefaultModel, StringComparison.OrdinalIgnoreCase));
    }
}
