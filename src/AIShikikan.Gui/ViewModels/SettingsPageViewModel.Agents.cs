using System;
using System.Collections.Generic;
using System.Linq;
using AIShikikan.Core.Services.Agents;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AIShikikan.Gui.ViewModels;

public partial class SettingsPageViewModel
{
    // Agent 管理
    [ObservableProperty]
    private IReadOnlyList<CliAgentDefinition> _userAgents = [];

    private void InitAgents()
    {
        UserAgents = AgentConfigService.LoadAll().ToList();
    }

    // Agent 管理(其余)

    [ObservableProperty]
    private CliAgentDefinition? _selectedAgent;

    [ObservableProperty]
    private string _newAgentName = string.Empty;

    [ObservableProperty]
    private string _newAgentExecutable = string.Empty;

    /// <summary>新建 Agent 的用途描述, 会作为子代理分派时的说明文本。</summary>
    [ObservableProperty]
    private string _newAgentDescription = string.Empty;

    [ObservableProperty]
    private string _agentExecutableEdit = string.Empty;

    [ObservableProperty]
    private string _agentArgsEdit = string.Empty;

    [ObservableProperty]
    private string _agentPlanArgsEdit = string.Empty;

    [ObservableProperty]
    private string _agentExtraArgsEdit = string.Empty;

    [ObservableProperty]
    private bool _agentAllowPlanNoArgsEdit;

    [ObservableProperty]
    private string _newAgentArgs = string.Empty;

    [ObservableProperty]
    private string _newAgentPlanArgs = string.Empty;

    [ObservableProperty]
    private string _newAgentExtraArgs = string.Empty;

    [ObservableProperty]
    private bool _newAgentAllowPlanNoArgs;

    partial void OnSelectedAgentChanged(CliAgentDefinition? value)
    {
        AgentExecutableEdit = value?.Executable ?? string.Empty;
        AgentArgsEdit = value is { Args.Count: > 0 } ? string.Join(" ", value.Args) : string.Empty;
        AgentPlanArgsEdit = value is { PlanArgs.Count: > 0 } ? string.Join(" ", value.PlanArgs) : string.Empty;
        AgentExtraArgsEdit = value is { ExtraArgs.Count: > 0 } ? string.Join(" ", value.ExtraArgs) : string.Empty;
        AgentAllowPlanNoArgsEdit = value?.AllowPlanModeWithoutArgs ?? false;
    }

    // Agent 管理
    [RelayCommand]
    private void AddAgent()
    {
        if (string.IsNullOrWhiteSpace(NewAgentName)) return;

        var name = NewAgentName.Trim();
        var id = name.Replace(" ", "-").ToLowerInvariant();

        var agent = new CliAgentDefinition
        {
            Id = id,
            Name = name,
            Executable = string.IsNullOrWhiteSpace(NewAgentExecutable) ? id : NewAgentExecutable.Trim(),
            Args = ParseArgs(NewAgentArgs),
            PlanArgs = ParseArgs(NewAgentPlanArgs),
            ExtraArgs = ParseArgs(NewAgentExtraArgs),
            AllowPlanModeWithoutArgs = NewAgentAllowPlanNoArgs,
            DefaultMode = "sync",
            RequireApproval = true,
            TimeoutMinutes = 30,
            Description = string.IsNullOrWhiteSpace(NewAgentDescription)
                ? "GUI 创建的自定义 Agent"
                : NewAgentDescription.Trim()
        };

        AgentConfigService.SaveUserAgent(agent);
        UserAgents = AgentConfigService.LoadAll().ToList();
        AppShell.Instance.NotifyDataChanged();
        NewAgentName = string.Empty;
        NewAgentExecutable = string.Empty;
        NewAgentDescription = string.Empty;
        NewAgentArgs = string.Empty;
        NewAgentPlanArgs = string.Empty;
        NewAgentExtraArgs = string.Empty;
        NewAgentAllowPlanNoArgs = false;
    }

    /// <summary>把空格分隔的参数模板解析为参数列表(支持 {prompt} 占位符)。</summary>
    private static List<string> ParseArgs(string input)
    {
        var parts = input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 ? parts.ToList() : [];
    }

    [RelayCommand]
    private void SaveAgentExecutable()
    {
        if (SelectedAgent is null) return;

        SelectedAgent.Executable = string.IsNullOrWhiteSpace(AgentExecutableEdit)
            ? SelectedAgent.Id
            : AgentExecutableEdit.Trim();
        SelectedAgent.Args = ParseArgs(AgentArgsEdit);
        SelectedAgent.PlanArgs = ParseArgs(AgentPlanArgsEdit);
        SelectedAgent.ExtraArgs = ParseArgs(AgentExtraArgsEdit);
        SelectedAgent.AllowPlanModeWithoutArgs = AgentAllowPlanNoArgsEdit;

        AgentConfigService.SaveUserAgent(SelectedAgent);
        UserAgents = AgentConfigService.LoadAll().ToList();
        AppShell.Instance.NotifyDataChanged();
    }

    [RelayCommand]
    private void RemoveAgent(CliAgentDefinition agent)
    {
        AgentConfigService.RemoveUserAgent(agent.Id);
        UserAgents = AgentConfigService.LoadAll().ToList();
        SelectedAgent = null;
        AppShell.Instance.NotifyDataChanged();
    }
}
