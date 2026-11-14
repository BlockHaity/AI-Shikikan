using System.Collections.Generic;
using AIShikikan.Core.Services;
using AIShikikan.Gui.Resources;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AIShikikan.Gui.ViewModels;

public partial class SettingsPageViewModel
{
    private readonly ThemeService _themeService;

    /// <summary>页面打开时的语言索引, 只用于判断"是否已切换语言、需要提示重启"。</summary>
    private int _currentLanguageIndex;

    public ThemeService ThemeService => _themeService;

    public IReadOnlyList<string> LanguageOptions { get; } = ["简体中文", "English"];

    [ObservableProperty]
    private int _languageIndex;

    [ObservableProperty]
    private bool _isDarkTheme;

    [ObservableProperty]
    private Bitmap? _backgroundPreview;

    // 预览位图由本类持有: 换绑时归还上一实例, 否则每次换背景/清除都泄漏一张整图(4K 几十 MB)。
    // 独立于生成属性的后备字段, 便于在同一处做所有权交接与换绑解绑。
    private Bitmap? _ownedPreview;

    partial void OnBackgroundPreviewChanged(Bitmap? value)
    {
        // 同一实例被重复赋值: 不是替换, 不动所有权
        if (ReferenceEquals(_ownedPreview, value)) return;

        var old = _ownedPreview;
        _ownedPreview = value;
        // 先换绑(上面已置新值)再延后一帧释放, 避免当前合成帧仍引用旧位图
        if (old is not null)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(
                old.Dispose, Avalonia.Threading.DispatcherPriority.Background);
        }
    }

    [ObservableProperty]
    private bool _hasBackground;

    [ObservableProperty]
    private bool _isRestartHintVisible;

    // 字体(标准 + 等宽两个可配置项)
    public IReadOnlyList<string> StandardFontOptions { get; } = ["系统默认", "自定义"];

    public IReadOnlyList<string> MonoFontOptions { get; } = ["系统默认", "自定义"];

    // 字体
    [ObservableProperty]
    private int _selectedStandardFontIndex;

    [ObservableProperty]
    private string _standardCustomFontText = string.Empty;

    [ObservableProperty]
    private int _selectedMonoFontIndex;

    [ObservableProperty]
    private string _monoCustomFontText = string.Empty;

    [ObservableProperty]
    private string _fontInfo = string.Empty;

    [ObservableProperty]
    private string _monoFontInfo = string.Empty;

    private void InitAppearance()
    {
        _currentLanguageIndex = _themeService.Language == "zh-CN" ? 0 : 1;
        IsDarkTheme = _themeService.IsDarkTheme;
        LanguageIndex = _currentLanguageIndex;
        InitFonts();
        _themeService.ThemeChanged += (_, isDark) => IsDarkTheme = isDark;
    }

    /// <summary>根据已保存的字体偏好初始化标准/等宽两个下拉框状态。</summary>
    private void InitFonts()
    {
        var std = _themeService.CustomFont;
        if (string.IsNullOrWhiteSpace(std))
        {
            SelectedStandardFontIndex = 0;
            FontInfo = "HarmonyOS Sans SC";
        }
        else if (std == "系统默认")
        {
            SelectedStandardFontIndex = 0;
            FontInfo = "系统默认";
        }
        else
        {
            StandardCustomFontText = std;
            SelectedStandardFontIndex = 1;
            FontInfo = std;
        }

        var mono = _themeService.MonoFont;
        if (string.IsNullOrWhiteSpace(mono))
        {
            SelectedMonoFontIndex = 0;
            MonoFontInfo = "CaskaydiaCove Nerd Font Mono";
        }
        else if (mono == "系统默认")
        {
            SelectedMonoFontIndex = 0;
            MonoFontInfo = "系统默认";
        }
        else
        {
            MonoCustomFontText = mono;
            SelectedMonoFontIndex = 1;
            MonoFontInfo = mono;
        }
    }

    partial void OnIsDarkThemeChanged(bool value)
    {
        _themeService.IsDarkTheme = value;
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = value
                ? Avalonia.Styling.ThemeVariant.Dark
                : Avalonia.Styling.ThemeVariant.Light;
        }
    }

    partial void OnLanguageIndexChanged(int value)
    {
        var lang = value == 0 ? "zh-CN" : "en-US";
        _themeService.Language = lang;
        App.I18nService.SetLanguage(lang);
        IsRestartHintVisible = value != _currentLanguageIndex;
    }

    partial void OnSelectedStandardFontIndexChanged(int value)
    {
        if (value == 1) return; // 自定义: 由文本输入即时应用

        _themeService.CustomFont = string.Empty;
        FontInfo = "HarmonyOS Sans SC";
    }

    partial void OnStandardCustomFontTextChanged(string value)
    {
        if (SelectedStandardFontIndex != 1 || string.IsNullOrWhiteSpace(value)) return;

        var font = value.Trim();
        _themeService.CustomFont = font;
        FontInfo = font;
    }

    partial void OnSelectedMonoFontIndexChanged(int value)
    {
        if (value == 1) return; // 自定义: 由文本输入即时应用

        _themeService.MonoFont = string.Empty;
        MonoFontInfo = "CaskaydiaCove Nerd Font Mono";
    }

    partial void OnMonoCustomFontTextChanged(string value)
    {
        if (SelectedMonoFontIndex != 1 || string.IsNullOrWhiteSpace(value)) return;

        var font = value.Trim();
        _themeService.MonoFont = font;
        MonoFontInfo = font;
    }

    [RelayCommand]
    private async Task SelectBackground()
    {
        var topLevel = GetMainWindow();
        if (topLevel is null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.Settings_SelectBg,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("图片") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp"] }
            ]
        });

        if (files.Count > 0)
        {
            _themeService.BackgroundImagePath = files[0].Path.LocalPath;
            UpdateBackgroundPreview(_themeService.BackgroundImagePath);
        }
    }

    private static Window? GetMainWindow()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
        {
            return lifetime.MainWindow;
        }

        return null;
    }

    [RelayCommand]
    private void ClearBackground()
    {
        _themeService.BackgroundImagePath = null;
        BackgroundPreview = null;
        HasBackground = false;
    }

    public void UpdateBackgroundPreview(string? path)
    {
        if (path is null)
        {
            BackgroundPreview = null;
            HasBackground = false;
            return;
        }

        try
        {
            BackgroundPreview = new Bitmap(path);
            HasBackground = true;
        }
        catch
        {
            BackgroundPreview = null;
            HasBackground = false;
        }
    }
}
