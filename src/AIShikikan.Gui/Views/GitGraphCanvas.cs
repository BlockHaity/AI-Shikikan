using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using AIShikikan.Core.Services.Git;
using AIShikikan.Gui.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace AIShikikan.Gui.Views;

/// <summary>
/// Git 提交图谱绘制控件: 泳道折线 + 合并曲线 + 提交节点。
/// 绘制方式移植自 SourceGit (MIT License) 的 Views/CommitGraph.cs
/// (DrawCurves / DrawAnchors 的几何算法与节点样式保持一致)。
/// </summary>
/// <remarks>
/// <para>
/// 为什么基类是 <see cref="Control"/> 而不是 Canvas: Avalonia 12 的 <c>Panel.Render</c> 是
/// <c>sealed override</c>(Panel 用它独占绘制 Background), 因此 <c>Canvas</c> 的任何子类都
/// <b>无法</b>重写 <see cref="Render"/>; 想在 "Canvas 子类" 上自定义绘制在 12.x 里编译不过。
/// 本控件不需要子元素, 所以直接用 <see cref="Control"/> 派生(与 SourceGit 原实现同款),
/// 在 XAML 里仍然当作"图谱画布"使用。
/// </para>
/// <para>
/// 为什么用 StreamGeometry 自绘, 而不是为每个节点/连线添加子元素:
/// ① 图谱要随主题切换、提交集合变化整体重绘, 子元素每次变化都要重新测量/排列,
///    一屏几十行就会有上百个控件的布局开销;
/// ② 连线是贝塞尔曲线(转弯处还是三次曲线), 用 Border/Path 子元素无法表达且难以对齐行高;
/// ③ 自绘把整张图压成一次 Render, 布局测量只剩一个矩形, 重绘时也不会产生额外合成层。
/// 因此本控件保持"零子元素", 全部图形在 <see cref="Render"/> 中用 StreamGeometry 画出。
/// </para>
/// </remarks>
public sealed class GitGraphCanvas : Control
{
    public static readonly StyledProperty<IEnumerable<GitGraphCommit>?> CommitsProperty =
        AvaloniaProperty.Register<GitGraphCanvas, IEnumerable<GitGraphCommit>?>(nameof(Commits));

    /// <summary>提交序列; 改变或集合内容变化时重建布局并重绘。</summary>
    public IEnumerable<GitGraphCommit>? Commits
    {
        get => GetValue(CommitsProperty);
        set => SetValue(CommitsProperty, value);
    }

    /// <summary>连线(合并曲线)线宽。</summary>
    private const double CurveThickness = 1.8;

    /// <summary>节点描边线宽。</summary>
    private const double DotThickness = 1.5;

    /// <summary>普通节点半径。</summary>
    private const double DefaultDotRadius = 3.2;

    /// <summary>HEAD 节点外圆半径。</summary>
    private const double HeadOuterRadius = 6;

    /// <summary>HEAD 节点内圆半径。</summary>
    private const double HeadInnerRadius = 3;

    /// <summary>合并节点外圆半径。</summary>
    private const double MergeRadius = 6;

    /// <summary>合并节点“+”号单臂长度。</summary>
    private const double PlusHalfLength = 3;

    /// <summary>
    /// 固定 10 色调色板(SourceGit 风格), 索引与 <see cref="GitGraphPath.Color"/> /
    /// <see cref="GitGraphLink.Color"/> / <see cref="GitGraphDot.Color"/> 对应。
    /// </summary>
    private static readonly Color[] s_palette =
    [
        Color.Parse("#E69F00"),
        Color.Parse("#2E8B57"),
        Color.Parse("#40E0D0"),
        Color.Parse("#808000"),
        Color.Parse("#D81B60"),
        Color.Parse("#C62828"),
        Color.Parse("#BDB76B"),
        Color.Parse("#7CB342"),
        Color.Parse("#4169E1"),
        Color.Parse("#00838F"),
    ];

    private static readonly SolidColorBrush[] s_brushes;

    private static readonly Pen[] s_curvePens;

    private static readonly Pen[] s_dotPens;

    /// <summary>取不到主题 Surface 时的浅色节点填充。</summary>
    private static readonly SolidColorBrush s_lightFill = new(Color.Parse("#FFFBFE"));

    /// <summary>取不到主题 Surface 时的深色节点填充。</summary>
    private static readonly SolidColorBrush s_darkFill = new(Color.Parse("#1C1B1F"));

    /// <summary>当前布局; 提交集合变化时整体替换, 而不是逐项增量修改。</summary>
    private GitGraphLayout _layout = GitGraphLayout.Empty;

    /// <summary>当前已订阅 CollectionChanged 的集合(用于换属性时退订旧集合)。</summary>
    private INotifyCollectionChanged? _observedCommits;

    static GitGraphCanvas()
    {
        s_brushes = new SolidColorBrush[s_palette.Length];
        s_curvePens = new Pen[s_palette.Length];
        s_dotPens = new Pen[s_palette.Length];

        for (var i = 0; i < s_palette.Length; i++)
        {
            var brush = new SolidColorBrush(s_palette[i]);
            s_brushes[i] = brush;

            s_curvePens[i] = new Pen(brush, CurveThickness)
            {
                LineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round,
            };
            s_dotPens[i] = new Pen(brush, DotThickness)
            {
                LineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round,
            };
        }
    }

    public GitGraphCanvas()
    {
        // 节点内部的填充色取自主题的 Surface: 明暗切换后必须整图重绘,
        // 否则旧填充色会一直留在画面上(主题属性变化不会自动让控件失效)。
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // 本控件没有子元素, 只报告图谱自身尺寸, 让 Auto 列按内容定宽定高
        // (不重写的话 Control 默认测成 0, 图谱会被裁掉)。
        var layout = _layout;
        if (layout.Paths.Count == 0 && layout.Links.Count == 0 && layout.Dots.Count == 0)
            return new Size(0, 0);

        return new Size(layout.Width, layout.Height);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        // 背景透明: 本控件不画背景, 让外层容器(卡片/滚动区域)的底色透上来。
        var layout = _layout;
        if (layout.Paths.Count == 0 && layout.Links.Count == 0 && layout.Dots.Count == 0)
            return;

        var rowHeight = GitGraphLayout.RowHeight;

        DrawCurves(context, layout, rowHeight);
        DrawAnchors(context, layout, rowHeight, ResolveNodeFill());
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == CommitsProperty)
            OnCommitsChanged(change);
    }

    private void OnCommitsChanged(AvaloniaPropertyChangedEventArgs change)
    {
        if (_observedCommits is not null)
        {
            _observedCommits.CollectionChanged -= OnCommitsCollectionChanged;
            _observedCommits = null;
        }

        var next = change.GetNewValue<IEnumerable<GitGraphCommit>?>();
        if (next is INotifyCollectionChanged observable)
        {
            _observedCommits = observable;
            observable.CollectionChanged += OnCommitsCollectionChanged;
        }

        RebuildLayout();
    }

    private void OnCommitsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RebuildLayout();
    }

    private void RebuildLayout()
    {
        var commits = Commits;
        if (commits is null)
        {
            _layout = GitGraphLayout.Empty;
        }
        else if (commits is IReadOnlyList<GitGraphCommit> list)
        {
            // 已经是只读列表时直接交给布局, 避免为了满足签名做一次整表复制。
            _layout = GitGraphLayout.Build(list);
        }
        else
        {
            _layout = GitGraphLayout.Build(commits.ToList());
        }

        // 布局尺寸变了要重新测量(Auto 列), 图形内容变了要重绘。
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>照 SourceGit 的 DrawCurves: 先画合并曲线(Link), 再画泳道折线(Path)。</summary>
    private static void DrawCurves(DrawingContext context, GitGraphLayout layout, double rowHeight)
    {
        foreach (var link in layout.Links)
        {
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(new Point(link.Start.X, link.Start.Y * rowHeight), false);
                ctx.QuadraticBezierTo(
                    new Point(link.Control.X, link.Control.Y * rowHeight),
                    new Point(link.End.X, link.End.Y * rowHeight),
                    true);
            }

            context.DrawGeometry(null, CurvePen(link.Color), geometry);
        }

        foreach (var path in layout.Paths)
        {
            var points = path.Points;

            // 只有一个点的路径画不出线段, 跳过(否则 Round 笔帽会渲染成一个孤立圆点)。
            if (points.Count < 2)
                continue;

            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                var last = new Point(points[0].X, points[0].Y * rowHeight);
                ctx.BeginFigure(last, false);

                for (var i = 1; i < points.Count; i++)
                {
                    var current = new Point(points[i].X, points[i].Y * rowHeight);

                    if (current.X > last.X)
                    {
                        // 向右下/右上换道: 以“当前X + 上一行Y”为控制点, 转弯干脆。
                        ctx.QuadraticBezierTo(new Point(current.X, last.Y), current, true);
                    }
                    else if (current.X < last.X)
                    {
                        // 向左换道: 行中间的过渡用三次曲线, 避免曲线与相邻泳道重叠;
                        // 路径最后一段不再继续换道, 用二次曲线直接落到终点。
                        if (i < points.Count - 1)
                        {
                            var midY = (last.Y + current.Y) / 2;
                            ctx.CubicBezierTo(
                                new Point(last.X, midY + 4),
                                new Point(current.X, midY - 4),
                                current,
                                true);
                        }
                        else
                        {
                            ctx.QuadraticBezierTo(new Point(last.X, current.Y), current, true);
                        }
                    }
                    else
                    {
                        // 同一泳道内直上直下。
                        ctx.LineTo(current, true);
                    }

                    last = current;
                }
            }

            context.DrawGeometry(null, CurvePen(path.Color), geometry);
        }
    }

    /// <summary>照 SourceGit 的 DrawAnchors: 普通节点 / HEAD 节点 / 合并节点三种样式。</summary>
    private void DrawAnchors(DrawingContext context, GitGraphLayout layout, double rowHeight, IBrush nodeFill)
    {
        foreach (var dot in layout.Dots)
        {
            var center = new Point(dot.Center.X, dot.Center.Y * rowHeight);
            var pen = DotPen(dot.Color);

            switch (dot.Type)
            {
                case GitGraphDotType.Head:
                    // 外圈用背景色填充 + 彩色描边, 内圈彩色实心: 视觉上像一个环。
                    context.DrawEllipse(nodeFill, pen, center, HeadOuterRadius, HeadOuterRadius);
                    context.DrawEllipse(
                        PaletteBrush(dot.Color), null, center, HeadInnerRadius, HeadInnerRadius);
                    break;

                case GitGraphDotType.Merge:
                    context.DrawEllipse(nodeFill, pen, center, MergeRadius, MergeRadius);
                    context.DrawLine(
                        pen,
                        new Point(center.X, center.Y - PlusHalfLength),
                        new Point(center.X, center.Y + PlusHalfLength));
                    context.DrawLine(
                        pen,
                        new Point(center.X - PlusHalfLength, center.Y),
                        new Point(center.X + PlusHalfLength, center.Y));
                    break;

                default:
                    context.DrawEllipse(
                        PaletteBrush(dot.Color), pen, center, DefaultDotRadius, DefaultDotRadius);
                    break;
            }
        }
    }

    /// <summary>
    /// 节点填充色跟随主题: 优先取应用资源的 Surface(与卡片底色一致),
    /// 取不到时按当前明暗回退到固定的浅/深底色。
    /// </summary>
    private IBrush ResolveNodeFill()
    {
        // ActualThemeVariant 已经把 ThemeVariantScope 的覆盖算进来; Default 时退回应用级请求值。
        var variant = ActualThemeVariant;
        if (variant == ThemeVariant.Default)
            variant = Application.Current?.RequestedThemeVariant ?? ThemeVariant.Light;

        var app = Application.Current;
        if (app is not null && app.TryGetResource("Surface", variant, out var value) &&
            value is ISolidColorBrush surface)
        {
            return surface;
        }

        return variant == ThemeVariant.Dark ? s_darkFill : s_lightFill;
    }

    private static Pen CurvePen(int color) => s_curvePens[color % GitGraphLayout.PaletteSize];

    private static Pen DotPen(int color) => s_dotPens[color % GitGraphLayout.PaletteSize];

    private static SolidColorBrush PaletteBrush(int color) => s_brushes[color % GitGraphLayout.PaletteSize];
}
