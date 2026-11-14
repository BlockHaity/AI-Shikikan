// Git 提交图谱布局。
//
// 算法移植自 SourceGit (MIT License): https://github.com/sourcegit-scm/sourcegit
//   原实现: src/Models/CommitGraph.cs（CommitGraph.Generate）与 src/Views/CommitGraph.cs（渲染）
//   Copyright (c) SourceGit contributors, MIT License.
//
// 与原实现的差异只有三处, 且都是为了适配 Canvas 自绘而不是 Avalonia 控件:
//   1. 去掉了高亮(IsHighlighted)分支, 只保留几何/颜色的计算;
//   2. 去掉了 LeftMargin / Color 回写提交对象的副作用, 改由调用方按输出自行布局;
//   3. 泳道宽度从 12 放大到 14(UnitWidth), 便于在 26px 行高下区分相邻泳道。
//
// 坐标系约定: Point.X 已经是像素(offsetX 直接按 UnitWidth 累加), Point.Y 是“行单位”,
// 渲染时乘 RowHeight 即可 —— 这样布局计算不依赖任何 DPI/缩放, 也便于按可视区裁剪。

using System;
using System.Collections.Generic;

using AIShikikan.Core.Services.Git;

using Avalonia;

namespace AIShikikan.Gui.ViewModels;

/// <summary>一条泳道(分支线)的折线顶点序列。</summary>
/// <remarks>
/// 用点序列而不是“lane 索引”记录一条线的形状, 是因为 git 图里同一条线在不同行的 x 会变化
/// (向左并道、向右让位), 只有点序列才能如实表达。
/// </remarks>
public sealed class GitGraphPath
{
    /// <summary>折线顶点。X 为像素, Y 为行单位。</summary>
    public List<Point> Points { get; } = [];

    /// <summary>调色板索引, 0..<see cref="GitGraphLayout.PaletteSize"/>-1。</summary>
    public int Color { get; init; }
}

/// <summary>一条二次贝塞尔连线(合并提交指向第二..N 个父提交)。</summary>
public sealed class GitGraphLink
{
    public Point Start { get; init; }

    /// <summary>二次贝塞尔控制点。X 为像素, Y 为行单位。</summary>
    public Point Control { get; init; }

    public Point End { get; init; }

    public int Color { get; init; }
}

/// <summary>提交节点的样式类别。</summary>
public enum GitGraphDotType
{
    /// <summary>普通提交。</summary>
    Default,

    /// <summary>当前 HEAD 指向的提交(SHA 外圈画空心环)。</summary>
    Head,

    /// <summary>合并提交(多于一个父提交)。</summary>
    Merge,
}

/// <summary>提交节点。</summary>
public sealed class GitGraphDot
{
    /// <summary>圆心。X 为像素, Y 为行单位。</summary>
    public Point Center { get; init; }

    public int Color { get; init; }

    public GitGraphDotType Type { get; init; }
}

/// <summary>
/// Git 提交图谱的纯布局结果: 直接喂给 Canvas 自绘的折线/连线/圆点集合。
/// </summary>
/// <remarks>
/// 算法移植自 SourceGit (MIT License) 的 <c>CommitGraph.Generate</c>, 提交顺序要求
/// <c>git log --topo-order</c>(新 → 旧)。
/// <para>
/// 为什么用 <see cref="PathHelper"/> 而不是固定 lane 数组: 固定 lane 数组隐含“第 i 条线的 x 由
/// i 唯一决定, 且任何一行都不能变”的前提, 但真实提交图里一条线会向左并道、向右让位, 也会在
/// 父提交走到别的列时提前终止并流。若按 lane 索引重排, 两条本来不相干的线会被压到同一列,
/// 渲染时出现同一格里的交叉错线、颜色也串到别的分支上。PathHelper 记录每条线自己的
/// LastX / 最后一个点, 推进时只做局部的水平位移, “一条线 = 一个对象”的身份在整段生命周期内
/// 不变, 因此线的形状与颜色天然不会串。
/// </para>
/// <para>
/// 为什么颜色需要回收(<see cref="ColorPicker.Recycle"/>): 颜色索引按“同时存活的路径”分配,
/// 路径一旦结束就归还队列。不回收的话长历史(上万提交)上颜色索引会一直单调递增, 取模后
/// 相邻泳道大面积复用同色; 原版 SourceGit 还会直接越出画笔数组。回收后同一时刻并存的线数
/// 决定用色数, 上限就是 <see cref="PaletteSize"/>。
/// </para>
/// </remarks>
public sealed class GitGraphLayout
{
    /// <summary>行高, 与右侧提交行保持一致(26px), 否则连线端点会与节点错位。</summary>
    public const double RowHeight = 26;

    /// <summary>泳道宽度。SourceGit 用 12, 这里放大到 14 以便区分相邻泳道。</summary>
    public const double UnitWidth = 14;

    /// <summary>调色板容量, 颜色索引恒在 0..9 之间。</summary>
    public const int PaletteSize = 10;

    public IReadOnlyList<GitGraphPath> Paths { get; }

    public IReadOnlyList<GitGraphLink> Links { get; }

    public IReadOnlyList<GitGraphDot> Dots { get; }

    /// <summary>绘制区宽度(像素), 已含半个泳道的余量与右侧留白。</summary>
    public double Width { get; }

    /// <summary>绘制区高度(像素) = 提交数 * <see cref="RowHeight"/>。</summary>
    public double Height { get; }

    /// <summary>空图谱。提交为空时返回它, 免得界面里到处判 null。</summary>
    public static GitGraphLayout Empty { get; } = new([], [], [], 0, 0);

    private GitGraphLayout(
        List<GitGraphPath> paths,
        List<GitGraphLink> links,
        List<GitGraphDot> dots,
        double width,
        double height)
    {
        Paths = paths;
        Links = links;
        Dots = dots;
        Width = width;
        Height = height;
    }

    /// <summary>按 <c>--topo-order</summary> 的提交序列(新 → 旧)计算图谱布局。</summary>
    public static GitGraphLayout Build(IReadOnlyList<GitGraphCommit> commits)
    {
        if (commits.Count == 0)
            return Empty;

        // 与 SourceGit 同名的局部常量。halfWidth 不是 UnitWidth/2 的随手写法, 而是“节点圆心到
        // 泳道左边界的距离”: offsetX 的起点 4 - halfWidth 就是为了让第一条泳道的圆心落在 4 + 半宽处。
        const double unitWidth = UnitWidth;
        const double halfWidth = unitWidth / 2;
        const double unitHeight = 1;
        const double halfHeight = 0.5;

        var paths = new List<GitGraphPath>();
        var links = new List<GitGraphLink>();
        var dots = new List<GitGraphDot>();

        // unsolved: 尚未走到目标提交的路径(每条都记着自己指望的下一个提交 hash)。
        // ended: 本行终止的路径, 循环末尾统一摘除并回收颜色(不能边遍历边删)。
        var unsolved = new List<PathHelper>();
        var ended = new List<PathHelper>();
        var offsetY = -halfHeight;
        var colorPicker = new ColorPicker();

        foreach (var commit in commits)
        {
            PathHelper? major = null;

            // 行单位坐标: 第一行从 -0.5 出发, 加 1 后正好是 0。
            offsetY += unitHeight;

            // 命中本提交的第一条路径接管主线(major), 其余命中者在本行并入主线后终止。
            var offsetX = 4 - halfWidth;
            foreach (var l in unsolved)
            {
                if (l.Next == commit.Hash)
                {
                    if (major is null)
                    {
                        offsetX += unitWidth;
                        major = l;

                        if (commit.Parents.Count > 0)
                        {
                            // 沿第一条父提交继续往下走, 并让位给下一行的偏移计算。
                            major.Next = commit.Parents[0];
                            major.Goto(offsetX, offsetY, halfHeight);
                        }
                        else
                        {
                            // 初始提交(无父提交): 这条线到此为止。
                            major.End(offsetX, offsetY, halfHeight);
                            ended.Add(l);
                        }
                    }
                    else
                    {
                        // 另一条线也指向本提交(分支汇合): 平移到主线所在列后结束, 不留断口。
                        l.End(major.LastX, offsetY, halfHeight);
                        ended.Add(l);
                    }
                }
                else
                {
                    // 与本行无关的路径: 依次右移一个泳道继续往下。
                    offsetX += unitWidth;
                    l.Pass(offsetX, offsetY, halfHeight);
                }
            }

            // 摘掉已结束的路径, 并把颜色还给调色板。
            foreach (var l in ended)
            {
                colorPicker.Recycle(l.Path.Color);
                unsolved.Remove(l);
            }
            ended.Clear();

            // 没有路径指向本提交: 它是一个新的分支头(或游离提交), 需要为它的父提交开一条新线。
            if (major is null)
            {
                offsetX += unitWidth;

                if (commit.Parents.Count > 0)
                {
                    major = new PathHelper(commit.Parents[0], colorPicker.Next(), new Point(offsetX, offsetY));
                    unsolved.Add(major);
                    paths.Add(major.Path);
                }
            }

            // 节点圆心取主线当前列; 无父提交的根提交没有主线, 落在 offsetX 上(颜色索引兜底为 0)。
            var position = new Point(major?.LastX ?? offsetX, offsetY);
            var dotColor = major?.Path.Color ?? 0;
            dots.Add(new GitGraphDot
            {
                Center = position,
                Color = dotColor,
                Type = commit.IsHead
                    ? GitGraphDotType.Head
                    : (commit.Parents.Count > 1 ? GitGraphDotType.Merge : GitGraphDotType.Default),
            });

            // 第 2..N 个父提交: 已经有一条线在等它就直接连一条贝塞尔曲线, 否则新开一条线。
            for (var j = 1; j < commit.Parents.Count; j++)
            {
                var parentHash = commit.Parents[j];
                PathHelper? parent = null;
                foreach (var candidate in unsolved)
                {
                    if (candidate.Next == parentHash)
                    {
                        parent = candidate;
                        break;
                    }
                }

                if (parent is not null)
                {
                    links.Add(new GitGraphLink
                    {
                        Start = position,
                        Control = new Point(parent.LastX, position.Y),
                        End = new Point(parent.LastX, offsetY + halfHeight),
                        Color = parent.Path.Color,
                    });
                }
                else
                {
                    // 该父提交此前没有任何线在等它(例如它只出现在合并提交的父列表里):
                    // 从本行的圆心斜着落到新泳道的半行位置, 再一路往下。
                    offsetX += unitWidth;
                    var l = new PathHelper(
                        parentHash,
                        colorPicker.Next(),
                        position,
                        new Point(offsetX, position.Y + halfHeight));
                    unsolved.Add(l);
                    paths.Add(l.Path);
                }
            }
        }

        // 收尾: 还没结束的线(比如仍指向仓库里不存在的提交, 或超出本次窗口的父提交)统一向下收口。
        // 横坐标沿用 SourceGit 原式 (i + 0.5) * unitWidth + 4。
        var endY = (commits.Count - 0.5) * unitHeight;
        for (var i = 0; i < unsolved.Count; i++)
        {
            var path = unsolved[i];

            // 只有一个点、且该点已经在这条收口线上: 再 End 一次只会多出一个重复顶点。
            if (path.Path.Points.Count == 1 && Math.Abs(path.Path.Points[0].Y - endY) < 0.0001)
                continue;

            path.End((i + 0.5) * unitWidth + 4, endY + halfHeight, halfHeight);
        }

        unsolved.Clear();

        // 宽度要覆盖所有折线与圆心, 再留半个泳道 + 4px 的边距, 免得节点被裁掉半颗。
        var maxX = 0.0;
        foreach (var path in paths)
        {
            foreach (var point in path.Points)
                maxX = Math.Max(maxX, point.X);
        }
        foreach (var dot in dots)
            maxX = Math.Max(maxX, dot.Center.X);

        var width = Math.Max(maxX + halfWidth + 4, unitWidth + 8);

        return new GitGraphLayout(paths, links, dots, width, commits.Count * RowHeight);
    }

    /// <summary>颜色索引分配器。</summary>
    /// <remarks>
    /// 队列式而不是“已用集合 + 递增游标”: 路径结束时把索引还回队列, 下一次申请优先复用回收的
    /// 索引, 于是整个图谱的颜色数与“同时存活的泳道数”同阶, 不会随提交总数增长。
    /// </remarks>
    private sealed class ColorPicker
    {
        public int Next()
        {
            if (_colorsQueue.Count == 0)
            {
                for (var i = 0; i < PaletteSize; i++)
                    _colorsQueue.Enqueue(i);
            }

            return _colorsQueue.Dequeue();
        }

        public void Recycle(int index)
        {
            // Contains 去重: 同一条线被重复回收会把索引在队列里塞两份, 该索引就会在
            // 同一时刻被两条线占用(两条线同色, 且可用颜色数被悄悄减半)。
            if (!_colorsQueue.Contains(index))
                _colorsQueue.Enqueue(index);
        }

        private readonly Queue<int> _colorsQueue = new();
    }

    /// <summary>一条泳道的推进状态机(逐字照 SourceGit 的 PathHelper)。</summary>
    /// <remarks>
    /// 三个方法对应三种行内情形, 之所以分开而不是合成一个“移动到 x”:
    /// <list type="bullet">
    /// <item><description><c>Pass</c>: 本行没有自己的提交, 只是路过; 向左让道时要多落到下半行,
    /// 免得折线与下一行的节点重叠。</description></item>
    /// <item><description><c>Goto</c>: 本行有提交且继续到父提交; 向左时若拐点已经低于上一个顶点,
    /// 再上抬半个行, 否则折线会往回折(甚至画出负高度的锯齿)。</description></item>
    /// <item><description><c>End</c>: 本行有提交但路径终止(初始提交, 或被主线并掉);
    /// 最后一定落到 (x, y) 上, 保证线段收在节点圆心。</description></item>
    /// </list>
    /// <para>
    /// 顶点用 <c>Add</c> 追加而不是直接 <c>Points.Add</c>: <c>_endY</c> 记住“已经画到的最下方 y”,
    /// 只接受更靠下的点, 借此吞掉同一 y 上的重复顶点(向左并道时会先加一个拐点再加主线端点)。
    /// </para>
    /// </remarks>
    private sealed class PathHelper
    {
        public PathHelper(string next, int color, Point start)
        {
            Next = next;
            LastX = start.X;
            _lastY = start.Y;

            Path = new GitGraphPath { Color = color };
            Path.Points.Add(start);
        }

        /// <summary>新开一条从 <paramref name="start"/> 直接落到 <paramref name="to"/> 的斜线(合并父提交用)。</summary>
        public PathHelper(string next, int color, Point start, Point to)
        {
            Next = next;
            LastX = to.X;
            _lastY = to.Y;

            Path = new GitGraphPath { Color = color };
            Path.Points.Add(start);
            Path.Points.Add(to);
        }

        public GitGraphPath Path { get; }

        /// <summary>这条线指望的下一提交 hash; 命中即说明本行就是它的目标行。</summary>
        public string Next { get; set; }

        public double LastX { get; private set; }

        /// <summary>路径只是路过本行。</summary>
        public void Pass(double x, double y, double halfHeight)
        {
            if (x > LastX)
            {
                Add(LastX, _lastY);
                Add(x, y - halfHeight);
            }
            else if (x < LastX)
            {
                Add(LastX, y - halfHeight);
                y += halfHeight;
                Add(x, y);
            }

            LastX = x;
            _lastY = y;
        }

        /// <summary>本行有该路径对应的提交, 且路径继续到首个父提交。</summary>
        public void Goto(double x, double y, double halfHeight)
        {
            if (x > LastX)
            {
                Add(LastX, _lastY);
                Add(x, y - halfHeight);
            }
            else if (x < LastX)
            {
                var minY = y - halfHeight;
                if (minY > _lastY)
                    minY -= halfHeight;

                Add(LastX, minY);
                Add(x, y);
            }

            LastX = x;
            _lastY = y;
        }

        /// <summary>本行有该路径对应的提交, 但路径到此终止。</summary>
        public void End(double x, double y, double halfHeight)
        {
            if (x > LastX)
            {
                Add(LastX, _lastY);
                Add(x, y - halfHeight);
            }
            else if (x < LastX)
            {
                Add(LastX, y - halfHeight);
            }

            Add(x, y);

            LastX = x;
            _lastY = y;
        }

        private void Add(double x, double y)
        {
            if (_endY < y)
            {
                Path.Points.Add(new Point(x, y));
                _endY = y;
            }
        }

        private double _lastY;
        private double _endY;
    }
}
