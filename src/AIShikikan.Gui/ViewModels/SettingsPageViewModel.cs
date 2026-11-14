using System;
using System.Collections.Generic;
using AIShikikan.Core.Services;
using AIShikikan.Gui.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using Material.Icons;

namespace AIShikikan.Gui.ViewModels;

/// <summary>设置分区。枚举顺序即左侧导航顺序, 也决定右侧视图的显示顺序。</summary>
public enum SettingsSectionKind
{
    Appearance,
    Providers,
    Agents,
    Mcp,
    About,
}

/// <summary>左侧导航项。</summary>
public sealed record SettingsSectionItem(SettingsSectionKind Kind, string Title, MaterialIconKind Icon);

/// <summary>
/// 设置页: 左侧分区导航 + 右侧详情。
/// </summary>
/// <remarks>
/// <para>
/// 具体设置项按职责拆到同名 partial 文件里:
/// <c>SettingsPageViewModel.Appearance.cs</c> / <c>.Providers.cs</c> / <c>.Agents.cs</c> /
/// <c>.Mcp.cs</c> / <c>.About.cs</c>。本文件只保留导航状态与初始化顺序, 避免又退回
/// "一个上千行的上帝类 + 一屏卡片瀑布流" 的形态。
/// </para>
/// <para>
/// 右侧不是用 DataTemplate 按类型动态换页, 而是五个常驻视图用 IsVisible 切换, 原因:
/// ① Native AOT 下 ViewLocator 的反射构建不可靠, 显式引用视图最稳;
/// ② 常驻可以保留每个分区的滚动位置与未提交的输入内容, 切回时不会丢草稿;
/// ③ 五个视图只在首次布局时测量一次, 后续切换只是一次 IsVisible 赋值, 没有重建开销。
/// </para>
/// </remarks>
public partial class SettingsPageViewModel : ViewModelBase
{
    /// <summary>
    /// 左侧导航项。索引必须与 <c>SettingsPageView.axaml</c> 中五个视图的
    /// <c>IntEqualsConverter</c> 参数一一对应, 增删分区要同时改两处。
    /// </summary>
    public IReadOnlyList<SettingsSectionItem> Sections { get; } =
    [
        new(SettingsSectionKind.Appearance, Strings.Settings_Appearance, MaterialIconKind.Palette),
        new(SettingsSectionKind.Providers, Strings.Settings_Providers, MaterialIconKind.ServerNetwork),
        new(SettingsSectionKind.Agents, Strings.Settings_Agents, MaterialIconKind.AccountBoxMultiple),
        new(SettingsSectionKind.Mcp, Strings.Settings_Mcp, MaterialIconKind.PuzzleOutline),
        new(SettingsSectionKind.About, Strings.Settings_About, MaterialIconKind.InfoOutline),
    ];

    /// <summary>当前选中的分区索引, 与 <see cref="Sections"/> 下标一致。</summary>
    [ObservableProperty]
    private int _selectedSectionIndex;

    /// <summary>当前选中的导航项(供右侧详情页标题使用)。</summary>
    public SettingsSectionItem SelectedSection =>
        Sections[Math.Clamp(SelectedSectionIndex, 0, Sections.Count - 1)];

    partial void OnSelectedSectionIndexChanged(int value) =>
        OnPropertyChanged(nameof(SelectedSection));

    public SettingsPageViewModel(ThemeService themeService)
    {
        _themeService = themeService;

        // 各分区的字段初始化留在自己的 partial 文件里, 这里只负责调用顺序。
        InitAppearance();
        InitProviders();
        InitAgents();
        InitMcp();
    }
}
