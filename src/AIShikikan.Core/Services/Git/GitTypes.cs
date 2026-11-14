namespace AIShikikan.Core.Services.Git;

/// <summary>Git 服务错误码。</summary>
/// <remarks>
/// 该枚举注册在 <c>AppJsonContext</c>(AOT 源生成上下文, A12 维护)里, 因此它的<b>数值编号属于
/// JSON 契约的一部分</b>。即使某个值当前无使用点(见 <see cref="EmptyRepo"/>), 也<b>不要删除或重排</b> ——
/// 重排会静默改变已序列化内容的含义。若将来真要移除, 应先把该值标记为弃用并保留一个显式编号。
/// </remarks>
public enum GitServiceError
{
    None,
    NotARepository,
    DetachedHead,
    /// <summary>预留, 当前无使用点: 空仓库(unborn HEAD)目前只由 <c>GitService.IsEmptyRepository</c>
    /// 以布尔值表达, 没有对应的失败路径返回这个码。保留是为了不打乱后续枚举值的编号。</summary>
    EmptyRepo,
    DirtyWorkTree,
    NotAncestor,
    InvalidArgument,
    CommandFailed
}

/// <summary>Git 命令执行结果。</summary>
public record GitCommandResult
{
    public int ExitCode { get; init; }
    public string Stdout { get; init; } = string.Empty;
    public string Stderr { get; init; } = string.Empty;
    public bool Succeeded => ExitCode == 0;
    public GitServiceError Error { get; init; } = GitServiceError.None;

    public static GitCommandResult Success(string stdout = "") => new() { ExitCode = 0, Stdout = stdout };
    public static GitCommandResult Failure(string stderr, GitServiceError error = GitServiceError.CommandFailed, int exitCode = -1)
        => new() { ExitCode = exitCode, Stderr = stderr, Error = error };
}

/// <summary>porcelain 状态中的单个文件条目。</summary>
public record GitFileStatus
{
    public required string Path { get; init; }
    public char IndexStatus { get; init; }
    public char WorkTreeStatus { get; init; }
    public bool IsUntracked => IndexStatus == '?' && WorkTreeStatus == '?';
    public bool IsStaged => IndexStatus is not (' ' or '?');
    public bool HasWorkTreeChange => WorkTreeStatus is not (' ' or '?');

    public string StatusLabel => (IndexStatus, WorkTreeStatus) switch
    {
        ('?', _) => "未跟踪",
        ('A', _) => "新增(已暂存)",
        ('M', ' ') => "已暂存修改",
        ('M', _) => "修改",
        ('D', ' ') => "已暂存删除",
        ('D', _) => "删除",
        ('R', _) => "重命名",
        ('C', _) => "复制",
        (_, 'M') => "修改",
        (_, 'D') => "删除",
        (' ', '?') => "未跟踪",
        _ => "变更"
    };
}

/// <summary>提交图谱中的单个提交(结构化数据, 供 GUI 自行绘制连线)。</summary>
/// <remarks>
/// 这里刻意不提供任何字符画/缩进信息: 分支线的走向由 GUI 用 Canvas 按 <see cref="Parents"/> 关系推导,
/// Core 只负责把 <c>git log</c> 的字段原样搬出来。旧的 <c>GitGraphLine</c>(GraphPart/CommitPart 两段字符)
/// 因此被删除 —— 字符画一旦进了数据层, GUI 就只能"显示"而不能"绘制"。
/// </remarks>
public sealed record GitGraphCommit
{
    /// <summary>完整 SHA(%H)。</summary>
    public required string Hash { get; init; }

    /// <summary>短 SHA(%h)。</summary>
    public required string ShortHash { get; init; }

    /// <summary>父提交的完整 SHA 列表; 无父提交(初始提交)时为空。</summary>
    public IReadOnlyList<string> Parents { get; init; } = [];

    /// <summary>该提交上的 ref 装饰(%D), 如 <c>HEAD -> vibe</c> / <c>origin/vibe</c> / <c>tag: v1.0.0</c>。</summary>
    public IReadOnlyList<string> Refs { get; init; } = [];

    public string Author { get; init; } = string.Empty;

    /// <summary>相对时间(%ar), 如 <c>2 hours ago</c>。</summary>
    public string RelativeDate { get; init; } = string.Empty;

    /// <summary>提交主题(%s)。</summary>
    public string Subject { get; init; } = string.Empty;

    /// <summary>是否为当前 HEAD 指向的提交(由 ref 装饰里的 <c>HEAD</c> 标记判定)。</summary>
    public bool IsHead { get; init; }

    /// <summary>供 GUI 显示的 ref 串, 多项以 <c> · </c> 连接。</summary>
    public string RefsText => string.Join(" · ", Refs);

    /// <summary>供 GUI 显示的作者 + 相对时间; 任一侧为空时只显示另一侧。</summary>
    public string MetaText => string.IsNullOrEmpty(RelativeDate)
        ? Author
        : (string.IsNullOrEmpty(Author) ? RelativeDate : $"{Author} · {RelativeDate}");
}
