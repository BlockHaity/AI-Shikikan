<div align="center">
  <img src="static/logo.jpg" width="200" height="200" alt="logo"></img>
  <br>
  <span style="color: gray; font-size: small;">图标由AI生成</span>
  <h1>AI-Shikikan</h1>
</div>

<h4 align="center">一个使用 .NET 10 C# 开发的 Agent 指挥官</h4>

<p align="center">
  <img src="https://img.shields.io/badge/Vibe%20Coding-1b8c?style=flat&logo=tensorflow&logoColor=white" alt="Vibe Coding">
  <img src="https://img.shields.io/badge/.NET%2010-512BD4?style=flat&logo=dotnet&logoColor=white" alt=".NET 10">
  <img src="https://img.shields.io/badge/C%23-239120?style=flat&logo=csharp&logoColor=white" alt="C#">
  <img src="https://img.shields.io/badge/License-MIT-green.svg" alt="MIT License">
</p>

---

## 它是什么

AI-Shikikan 是一款可以将多个终端 Agent 集合在一起，并让 AI 统一指挥调度这些 Agent 的图形程序。

你可以把它理解为：**一个 AI 指挥官，能调度 Claude Code、OpenCode、DeepSeek Harness 等工具协同完成复杂任务。**

```
用户请求 → AI指挥官 → 分析任务 → 调用子Agent → 汇总结果 → 返回用户
                ↑
        人格/专家注入
```

## 功能

- **多 Agent 调度**：让 AI 调用主流 Agent 程序（Claude Code、OpenCode、DeepSeek Harness、Codex CLI、Gemini CLI）
- **可配置模型**：为不同 Agent 使用不同的模型完成对应任务
- **人格/专家注入**：对指挥官自身/Agent 程序注入角色扮演或专家文件
- **Git 检查点**：每条用户消息自动记录检查点，支持 Commit/tag 标记、回滚与派生；子 Agent 直接在当前分支运行，产出由检查点兜底
- **并发隔离**：以「工作树 + 当前分支」为键管理执行权，同分支可多会话并发，跨分支互斥

## 支持的 LLM API

- **OpenAI Style**：OpenAI、Azure OpenAI、DeepSeek 等兼容接口
- **Anthropic Style**：Anthropic Claude 原生接口

## 快速开始

### 构建

```bash
# 构建当前平台的三种变体（输出到 artifacts/）
./build.sh                # = ./build.sh all，三变体全部构建并打包
./build.sh aot            # 只构建 Native AOT（无需 .NET 运行时）
./build.sh selfcontained  # 只构建自带 .NET 运行时
./build.sh dotnet         # 只构建框架依赖（需目标机已装 .NET 运行时）
./build.sh clean          # 清理 artifacts/

# 覆盖构建配置
CONFIGURATION=Debug ./build.sh selfcontained
```

> 脚本只构建**当前平台**（架构由 `uname` 自动探测，无 `ARCH` 覆盖）；Linux / macOS / Windows × x64 / arm64 的交叉构建由 CI 各 runner 分别完成。

Windows 对应 `.\build.ps1 [all|aot|selfcontained|dotnet|clean|help] -Configuration Release`，参数而非环境变量（与 sh 版并不等价）。

### 开发调试

```bash
./debug.sh                     # dotnet run 启动 GUI（不 publish，秒级迭代）
./debug.sh doctor              # 诊断环境（其余参数原样透传给程序）
./debug.sh --no-build doctor   # 跳过编译，只跑上次的产物
```

Windows 对应 `.\debug.ps1 [-NoBuild] [-Configuration Debug] [app arguments...]`——用 `-NoBuild` 而非 `--no-build`，`$env:NO_BUILD=1` 同样有效。

### 运行发布产物

```bash
./artifacts/dotnet/AIShikikan.Gui           # 框架依赖
./artifacts/selfcontained/AIShikikan.Gui   # 自带 .NET 运行时
./artifacts/aot/AIShikikan.Gui             # Native AOT
```

三个产物都支持 `--version` 与 `doctor` 子命令：

```bash
./artifacts/dotnet/AIShikikan.Gui --version
./artifacts/dotnet/AIShikikan.Gui doctor
```

## 打包与软件源

主仓库只产出 `zip` / `tar.gz` 完整应用归档，并附带 `index.json` —— 记录归档内每个文件来自哪个模块（`worker` / `core` / `gui`）及模块依赖链（`worker ← core ← gui`）。apt / rpm / pacman 系统包由统一软件源仓库 [BlockHaity/Packages](https://github.com/BlockHaity/Packages) 基于该索引构建；该仓库同时托管 BlockHaity 名下的其他应用，AI-Shikikan 只是其中一个 `apps/ai-shikikan/` 应用配置。

Linux 归档只有 `AOT` 与 `dotnet` 两种变体，不再自带 .NET 运行时；系统包将 `dotnet-runtime` 声明为依赖，由包管理器安装运行时。Windows / macOS 仍保留 `selfcontained`。

```
主仓库 Release（zip/tar + index.json）
        │ repository_dispatch (app=ai-shikikan)
        ▼
BlockHaity/Packages：按应用拆包 → 合并已有包 → 生成仓库元数据 → gh-pages
```

### 仓库配置

软件源仓库地址取自 [release.yml](.github/workflows/release.yml) 的 `SOURCE_REPOSITORY`（默认 `BlockHaity/Packages`，可用仓库变量覆盖）。

1. 创建软件源仓库 `BlockHaity/Packages`（公开），把本地 `app-source/` 目录推送上去。
2. 软件源仓库 Settings → Pages → Source 选择 `gh-pages` 分支。
3. 在本仓库 Settings → Secrets and variables → Actions 新建 Secret `PACKAGES_DISPATCH_TOKEN`：一个有软件源仓库 `contents: write` 权限的 Personal Access Token。跨仓库 `repository_dispatch` 必须用 PAT，`GITHUB_TOKEN` 只作用于当前仓库。
4. 未配置该 Secret 时发布仍会成功，只跳过自动触发；此时到软件源仓库 Actions 页面手动 Run workflow 并填 `app=ai-shikikan` 与版本号即可重建。
5. 两个仓库均为公开仓库，软件源仓库读取本仓库 Release 资产无需额外令牌。

Linux 一键添加软件源并安装：

```bash
curl -fsSL https://packages.blockhaity.eu.org/releases/install.sh | sudo bash -s -- ai-shikikan
```

脚本自动识别 apt / dnf / pacman；其他安装方式见软件源仓库 README。

手动运行 `Debug Build` 时，默认会把 Linux `dotnet` 调试包发布到
`https://packages.blockhaity.eu.org/debug/`（独立仓库 ID `blockhaity-debug`），
不会改动稳定源。该功能需要软件源仓库配置 Secret `MAIN_REPO_TOKEN`（可读取本仓库
Actions artifacts 的 PAT）；关闭 Debug Build 的 `packages` 输入可只保留 artifacts。

## 配置

配置文件存放在用户目录：

| 平台 | 配置目录 |
|------|----------|
| Linux | `~/.config/ai-shikikan/` |
| macOS | `~/Library/Application Support/AI-Shikikan/Config/` |
| Windows | `%APPDATA%\AI-Shikikan\Config\` |

### 核心配置文件

| 文件 | 说明 |
|------|------|
| `providers.toml` | LLM Provider 配置（API Key、模型、端点） |
| `agents.toml` | Agent 定义（可执行文件、参数、专长） |
| `mcp-servers.toml` | MCP 服务器定义（stdio / http / sse，默认不内置任何服务器） |
| `models.toml` | 模型上下文窗口与价格（可选，缺失时从 Provider API 获取） |
| `personas/` | 人格/专家 Markdown(YAML frontmatter) 文件目录 |
| `templates/` | 任务模板 TOML 文件目录 |
| `roster.prompt` | Roster 注入模板 |

### 示例配置

参考 `templates/config/` 目录中的示例文件。

**providers.toml 示例：**
```toml
active_provider_id = "anthropic"

[[providers]]
id = "anthropic"
name = "Anthropic"
kind = "Anthropic"
base_url = "https://api.anthropic.com"
api_key = "sk-ant-..."
default_model = "claude-sonnet-4-20250514"
```

**agents.toml 示例：**
```toml
rules = "优先选择专长与任务匹配的 Agent"

[[agents]]
id = "claude"
name = "Claude Code"
executable = "claude"
args = ["-p", "{prompt}"]
description = "Anthropic 官方编码 Agent"
```

## 默认 Agent

首次启动会自动生成 `agents.toml`（含以下默认 Agent），可自由修改或删除；用户配置以文件为准，删除后不会恢复。

| Agent | 可执行文件 | 专长 |
|-------|-----------|------|
| Claude Code | `claude` | 编码、重构、测试 |
| Codex CLI | `codex` | 修复、小步修改、lint |
| Gemini CLI | `gemini` | 搜索、研究、多模态 |
| OpenCode | `opencode` | 通用、跨栈、脚本 |
| DeepSeek Harness | `dsh` | DeepSeek 官方 Harness、插件化运行时 |

## Git 检查点

每条用户消息自动记录检查点，支持 Commit/tag 标记与完整生命周期管理。

| 功能 | 说明 |
|------|------|
| Commit/tag 检查点 | 每条用户消息生成检查点，记录 HEAD commit 并打 `ai-shikikan/checkpoint/<id>` tag |
| 每条消息检查点 | 消息发送即创建检查点，确保可回滚 |
| 非 Git 降级 | 未初始化 Git 时聊天仍可用，检查点/Git 写工具不可用 |
| 工作区并发隔离 | 以「工作树 + 当前分支」为键：同 worktree 同分支可多会话并发，跨分支互斥 |
| 子 Agent 不自动建分支 | 子 Agent 直接在当前分支运行，产出由检查点兜底 |
| Checkpoint 卡片 | 每条检查点支持 Reset（重置）、Revert（反向提交）、Fork（派生新分支） |

## 架构

两个项目，`AIShikikan.Gui` 单向依赖 `AIShikikan.Core`：

```
src/
├── AIShikikan.Core/       - 核心逻辑（类库，AOT 兼容，不依赖 Avalonia）
│   ├── Services/Git       - Git 检查点服务 (Commit/tag + Reset/Revert/Fork)
│   ├── Services/Engine    - Agent 调度引擎
│   ├── Services/Agents    - Agent 定义与配置
│   ├── Services/Llm       - LLM 客户端 (OpenAI/Anthropic)
│   ├── Services/Personas  - 人格/专家管理
│   ├── Services/Templates - 任务模板
│   ├── Services/Tools     - 内置工具集
│   ├── Services/Mcp       - MCP 客户端 (stdio/http/sse)
│   ├── Services/Session   - 会话运行时与工作区并发协调
│   ├── Services/Usage     - 用量统计与模型档案
│   └── DefaultConfig/     - 内嵌默认配置
└── AIShikikan.Gui/        - 图形界面 (Avalonia)
    ├── ViewModels/        - MVVM 视图模型
    ├── Views/             - Avalonia XAML 视图
    ├── Services/          - GUI 层服务 (动态主题、图片附件、背景取色)
    └── Resources/         - 双语字符串
```

## 鸣谢

### 库

- [Anthropic.SDK](https://www.nuget.org/packages/Anthropic.SDK/)
- [Azure.AI.OpenAI](https://www.nuget.org/packages/Azure.AI.OpenAI/)
- [Avalonia](https://www.nuget.org/packages/Avalonia/)
- [Avalonia.Desktop](https://www.nuget.org/packages/Avalonia.Desktop/)
- [AvaloniaUI.DiagnosticsSupport](https://www.nuget.org/packages/AvaloniaUI.DiagnosticsSupport/)
- [CCSWE.Avalonia.Material](https://www.nuget.org/packages/CCSWE.Avalonia.Material/)
- [CommunityToolkit.Mvvm](https://www.nuget.org/packages/CommunityToolkit.Mvvm/)
- [Markdown.Avalonia](https://www.nuget.org/packages/Markdown.Avalonia/)
- [Material.Icons.Avalonia](https://www.nuget.org/packages/Material.Icons.Avalonia/)
- [MaterialColorUtilities](https://www.nuget.org/packages/MaterialColorUtilities/)
- [OpenAI](https://www.nuget.org/packages/OpenAI/)
- [ScottPlot.Avalonia](https://www.nuget.org/packages/ScottPlot.Avalonia/)
- [Tomlyn](https://www.nuget.org/packages/Tomlyn/)
- [YamlDotNet](https://www.nuget.org/packages/YamlDotNet/)

### 字体

- [HarmonyOS Sans SC](https://developer.huawei.com/consumer/cn/design/resource/) — 华为, 依据 *HarmonyOS Sans 字体许可协议* 使用(默认标准字体)
- [CaskaydiaCove Nerd Font Mono](https://github.com/ryanoasis/nerd-fonts) — Nerd Fonts 项目, 依据 *SIL Open Font License 1.1* 使用(默认等宽字体)

字体文件与许可文本位于 `src/AIShikikan.Gui/Assets/Fonts/`。

## 贡献者

![贡献者图片列表](https://contrib.rocks/image?repo=BlockHaity/AI-Shikikan)
