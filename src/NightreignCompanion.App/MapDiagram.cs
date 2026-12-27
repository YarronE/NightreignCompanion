using System.Globalization;
using System.Windows;
using System.Windows.Media;
using NightreignCompanion.Core;

namespace NightreignCompanion.App;

internal sealed class MapDiagram : FrameworkElement
{
    internal SessionDocument Session { get; private set; } = new();
    internal RoutePlan Plan { get; private set; } = new();
    internal bool IsOverlay { get; init; }

    internal void Update(SessionDocument session, RoutePlan plan)
    {
        Session = session;
        Plan = plan;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 150 || height < 120) return;
        var bounds = new Rect(0, 0, width, height);
        if (!IsOverlay)
        {
            drawing.DrawRoundedRectangle(Palette.Input, new Pen(Palette.Line, 1), bounds, 10, 10);
            var gridPen = new Pen(Palette.Brush("#172537"), 1);
            for (var x = 36.0; x < width; x += 48) drawing.DrawLine(gridPen, new Point(x, 56), new Point(x, height - 32));
            for (var y = 56.0; y < height - 30; y += 48) drawing.DrawLine(gridPen, new Point(22, y), new Point(width - 22, y));
        }
        else
        {
            drawing.DrawRoundedRectangle(Palette.Brush("#E6070A10"), new Pen(Palette.Line, 1), new Rect(8, 8, Math.Min(width - 16, 720), 90), 8, 8);
        }
        var source = Session.SourceMode == "synthetic" ? "合成示例" : "手动输入";
        Text(drawing, $"{source} · 路线示意", 18, 17, 16, Palette.Gold, Math.Max(100, width - 36));
        Text(drawing, "独立坐标示意，未对齐游戏地图", 18, 43, 13, Palette.Muted, Math.Max(100, width - 36));
        if (IsOverlay)
        {
            var first = Plan.Stops.FirstOrDefault();
            Text(drawing, first is null ? "暂无可画路线" : $"下一站  {first.Name} · {first.Reasons.FirstOrDefault()}", 18, 68, 13, Palette.Text, Math.Min(width - 36, 690));
        }
        var top = IsOverlay ? 125.0 : 100.0;
        var usableHeight = Math.Max(20, height - top - 65);
        Point Position(MapPoint point) => new(60 + point.X * (width - 120), top + point.Y * usableHeight);
        var nodes = Session.Nodes.Where(n => n.Day == Session.Day && n.Position is not null).ToDictionary(n => n.Id);
        if (!IsOverlay)
        {
            foreach (var edge in Session.Edges.Where(e => e.Confirmed))
                if (nodes.TryGetValue(edge.From, out var from) && nodes.TryGetValue(edge.To, out var to))
                    drawing.DrawLine(new Pen(Palette.Line, 1), Position(from.Position!), Position(to.Position!));
        }
        if (Plan.HasDrawablePath)
        {
            for (var i = 1; i < Plan.PathNodeIds.Length; i++)
            {
                if (!nodes.TryGetValue(Plan.PathNodeIds[i - 1], out var from) || !nodes.TryGetValue(Plan.PathNodeIds[i], out var to)) continue;
                var start = Position(from.Position!);
                var end = Position(to.Position!);
                drawing.DrawLine(new Pen(Palette.Brush("#354974A4"), 11), start, end);
                drawing.DrawLine(new Pen(Palette.Blue, 2.7), start, end);
                var delta = end - start;
                if (delta.Length > 30)
                {
                    delta.Normalize();
                    var tip = start + (end - start) * .61;
                    var normal = new Vector(-delta.Y, delta.X);
                    drawing.DrawLine(new Pen(Palette.Blue, 2.7), tip, tip - delta * 10 + normal * 5);
                    drawing.DrawLine(new Pen(Palette.Blue, 2.7), tip, tip - delta * 10 - normal * 5);
                }
            }
        }
        foreach (var node in nodes.Values)
        {
            var isCurrent = node.Id == Session.CurrentNodeId;
            var completed = Session.CompletedNodeIds.Contains(node.Id);
            var skipped = Session.SkippedNodeIds.Contains(node.Id);
            var order = -1;
            for (var i = 0; i < Plan.Stops.Length; i++) if (Plan.Stops[i].NodeId == node.Id) order = i;
            if (IsOverlay && !isCurrent && order < 0) continue;
            var p = Position(node.Position!);
            var color = isCurrent ? Palette.Gold : order >= 0 ? Palette.Blue : Palette.Muted;
            drawing.DrawEllipse(Palette.Panel, new Pen(color, order >= 0 || isCurrent ? 2 : 1), p, order >= 0 ? 15 : 8, order >= 0 ? 15 : 8);
            if (order >= 0) Text(drawing, (order + 1).ToString(CultureInfo.InvariantCulture), p.X - 5, p.Y - 10, 14, color, 30);
            else if (isCurrent) drawing.DrawEllipse(Palette.Gold, null, p, 3, 3);
            else if (skipped) Text(drawing, "×", p.X - 5, p.Y - 11, 15, Palette.Muted, 30);
            else if (completed) drawing.DrawEllipse(Palette.Muted, null, p, 3, 3);
            if (!isCurrent && order < 0) continue;
            var label = isCurrent ? $"当前位置 · {node.Name}" : node.Name + (completed ? " · 已完成" : skipped ? " · 已跳过" : "");
            var labelWidth = Math.Min(180, width - 30);
            var labelX = Math.Clamp(p.X - 60, 12, width - labelWidth - 12);
            var labelY = p.Y + (order % 2 == 1 ? 46 : 22);
            if (IsOverlay) drawing.DrawRoundedRectangle(Palette.Brush("#E6070A10"), null, new Rect(labelX - 4, labelY - 2, labelWidth + 8, 28), 4, 4);
            Text(drawing, label, labelX, labelY, 13, color, labelWidth);
        }
        if (nodes.Count == 0) Text(drawing, "当前日期没有已确认坐标", 28, top + 30, 16, Palette.Muted, width - 56);
        if (!IsOverlay) Text(drawing, "线段仅表示输入的连接关系；序号表示推荐顺序", 18, height - 30, 12, Palette.Muted, width - 36);
    }

    private void Text(DrawingContext drawing, string text, double x, double y, double size, Brush brush, double maxWidth)
    {
        var formatted = new FormattedText(text, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
            new Typeface("Microsoft YaHei UI"), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        { MaxTextWidth = Math.Max(20, maxWidth), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        drawing.DrawText(formatted, new Point(x, y));
    }
}
