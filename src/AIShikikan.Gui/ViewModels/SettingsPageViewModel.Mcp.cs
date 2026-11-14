using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using AIShikikan.Core.Services.Mcp;
using AIShikikan.Gui.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AIShikikan.Gui.ViewModels;

/// <summary>MCP 服务器条目: 列表展示 + 选中后进入编辑区; StatusText 提供连接状态/工具数。</summary>
public partial class McpItemViewModel : ObservableObject
{
    private readonly McpServerDefinition _def;

    public McpItemViewModel(McpServerDefinition def) => _def = def;

    public string Id => _def.Id;
    public string Name => string.IsNullOrWhiteSpace(_def.Name) ? _def.Id : _def.Name;

    /// <summary>底层配置定义(编辑保存时直接修改此实例)。</summary>
    public McpServerDefinition Definition => _def;

    public string CommandSummary => McpHttpClient.IsHttpTransport(_def.Transport)
        ? $"[{_def.Transport}] {_def.Url}"
        : $"{_def.Command} {string.Join(' ', _def.Args)}".Trim();

    public bool IsConnected { get; private set; }

    public string StatusText { get; private set; } = string.Empty;

    /// <summary>读取当前连接状态(供列表重建时刷新)。</summary>
    public void Probe()
    {
        var mcp = AppShell.Instance.Runtime.Mcp;
        IsConnected = mcp.IsConnected(_def.Id);
        var toolCount = mcp.EnumerateTools().Count(t =>
            t.ServerId.Equals(_def.Id, StringComparison.OrdinalIgnoreCase));
        StatusText = IsConnected
            ? string.Format(Strings.Settings_McpToolCount, toolCount)
            : Strings.Settings_McpNotConnected;
    }

    /// <summary>配置被编辑保存后刷新行内展示。</summary>
    public void RefreshDisplay()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(CommandSummary));
    }
}

public partial class SettingsPageViewModel
{
    // MCP 服务器管理
    public ObservableCollection<McpItemViewModel> McpItems { get; } = [];

    public IReadOnlyList<string> McpTransportOptions { get; } = ["stdio", "http", "sse"];

    /// <summary>当前选择的传输方式是否为 stdio(决定新增表单显示命令/参数/环境变量还是 URL)。</summary>
    public bool IsStdioTransport => NewMcpTransportIndex == 0;

    /// <summary>当前选择的传输方式是否为 http/sse(显示 URL 输入)。</summary>
    public bool IsHttpTransport => NewMcpTransportIndex > 0;

    [ObservableProperty]
    private string _newMcpName = string.Empty;

    [ObservableProperty]
    private int _newMcpTransportIndex;

    partial void OnNewMcpTransportIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsStdioTransport));
        OnPropertyChanged(nameof(IsHttpTransport));
    }

    [ObservableProperty]
    private string _newMcpUrl = string.Empty;

    [ObservableProperty]
    private string _newMcpCommand = string.Empty;

    [ObservableProperty]
    private string _newMcpArgs = string.Empty;

    [ObservableProperty]
    private string _newMcpEnv = string.Empty;

    [ObservableProperty]
    private string _mcpStatus = string.Empty;

    [RelayCommand]
    private void AddMcpServer()
    {
        if (string.IsNullOrWhiteSpace(NewMcpName)) return;

        var transport = McpTransportOptions[Math.Min(NewMcpTransportIndex, McpTransportOptions.Count - 1)];
        if (transport == "stdio" && string.IsNullOrWhiteSpace(NewMcpCommand)) return;
        if (transport != "stdio" && string.IsNullOrWhiteSpace(NewMcpUrl)) return;

        var name = NewMcpName.Trim();
        var id = name.ToLowerInvariant().Replace(" ", "-");
        var def = new McpServerDefinition
        {
            Id = id,
            Name = name,
            Transport = transport,
            Url = NewMcpUrl.Trim(),
            Command = NewMcpCommand.Trim(),
            Args = ParseArgs(NewMcpArgs),
            Env = ParseEnv(NewMcpEnv),
            Enabled = true
        };

        McpConfigService.Upsert(def);
        ReloadMcpItems();
        _ = ReconnectAsync();

        NewMcpName = string.Empty;
        NewMcpTransportIndex = 0;
        NewMcpUrl = string.Empty;
        NewMcpCommand = string.Empty;
        NewMcpArgs = string.Empty;
        NewMcpEnv = string.Empty;
    }

    [ObservableProperty]
    private McpItemViewModel? _selectedMcpItem;

    [ObservableProperty]
    private int _mcpEditTransportIndex;

    [ObservableProperty]
    private string _mcpEditUrl = string.Empty;

    [ObservableProperty]
    private string _mcpEditCommand = string.Empty;

    [ObservableProperty]
    private string _mcpEditArgs = string.Empty;

    [ObservableProperty]
    private string _mcpEditEnv = string.Empty;

    [ObservableProperty]
    private bool _mcpEditEnabled;

    public bool IsMcpEditStdio => McpEditTransportIndex == 0;

    public bool IsMcpEditHttp => McpEditTransportIndex > 0;

    partial void OnMcpEditTransportIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsMcpEditStdio));
        OnPropertyChanged(nameof(IsMcpEditHttp));
    }

    partial void OnSelectedMcpItemChanged(McpItemViewModel? value)
    {
        var def = value?.Definition;
        var transport = (def?.Transport ?? "stdio").Trim().ToLowerInvariant();
        McpEditTransportIndex = transport switch
        {
            "http" or "streamable-http" or "streamable_http" => 1,
            "sse" => 2,
            _ => 0
        };
        McpEditUrl = def?.Url ?? string.Empty;
        McpEditCommand = def?.Command ?? string.Empty;
        McpEditArgs = def is { Args.Count: > 0 } ? string.Join(" ", def.Args) : string.Empty;
        McpEditEnv = def?.Env is { Count: > 0 }
            ? string.Join("\n", def.Env.Select(kv => $"{kv.Key}={kv.Value}"))
            : string.Empty;
        McpEditEnabled = def?.Enabled ?? false;
    }

    /// <summary>保存选中 MCP 服务器的编辑(含启用开关), 随后后台重连。</summary>
    [RelayCommand]
    private void SaveMcpServer()
    {
        var item = SelectedMcpItem;
        if (item is null) return;

        var def = item.Definition;
        var transport = McpTransportOptions[Math.Min(McpEditTransportIndex, McpTransportOptions.Count - 1)];
        if (transport == "stdio" && string.IsNullOrWhiteSpace(McpEditCommand)) return;
        if (transport != "stdio" && string.IsNullOrWhiteSpace(McpEditUrl)) return;

        def.Transport = transport;
        def.Url = McpEditUrl.Trim();
        def.Command = McpEditCommand.Trim();
        def.Args = ParseArgs(McpEditArgs);
        def.Env = ParseEnv(McpEditEnv);
        def.Enabled = McpEditEnabled;

        McpConfigService.Upsert(def);
        item.RefreshDisplay();
        _ = ReconnectAsync();
    }

    /// <summary>移除选中的 MCP 服务器并重连。</summary>
    [RelayCommand]
    private void RemoveSelectedMcpServer()
    {
        var item = SelectedMcpItem;
        if (item is null) return;

        McpConfigService.Remove(item.Id);
        SelectedMcpItem = null;
        ReloadMcpItems();
        _ = ReconnectAsync();
    }

    [RelayCommand]
    private async Task RefreshMcp() => await ReconnectAsync().ConfigureAwait(true);

    /// <summary>重连全部启用服务器并展示结果消息。</summary>
    private async Task ReconnectAsync()
    {
        McpStatus = "连接中…";
        var messages = await AppShell.Instance.Runtime.RefreshMcpToolsAsync().ConfigureAwait(true);
        McpStatus = string.Join("\n", messages);
        ReloadMcpItems();
    }

    /// <summary>按最新配置重建 MCP 条目列表(刷新状态列)。</summary>
    public void ReloadMcpItems()
    {
        McpItems.Clear();
        foreach (var def in McpConfigService.LoadAll())
        {
            var item = new McpItemViewModel(def);
            item.Probe();
            McpItems.Add(item);
        }
    }

    /// <summary>解析 KEY=VALUE 行序列为环境变量表。</summary>
    private static Dictionary<string, string> ParseEnv(string input) =>
        input.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split('=', 2))
            .Where(p => p.Length == 2 && p[0].Trim().Length > 0)
            .ToDictionary(p => p[0].Trim(), p => p[1].Trim());

    private void InitMcp()
    {
        ReloadMcpItems();
    }
}
