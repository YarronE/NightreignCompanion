using System.Windows;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal enum OverlayCorner { RightTop, LeftTop, RightBottom, LeftBottom }
internal enum OverlayPlacement { Corner, Map, Equipment, RelicDetail, RelicCandidate, Field }
internal sealed record GameOverlayCard(string Title, string Body, string Detail, string Help, OverlayPlacement Placement = OverlayPlacement.Corner, double? DetailBottom = null)
{
    internal bool Silent { get; init; }
    internal bool ExplainFirst { get; init; }
    internal CoachDecision? Coach { get; init; }
    internal RiteHint? Rite { get; init; }
    internal FieldPin? Pin { get; init; }
    internal JourneyStep[]? Route { get; init; }
    internal MapCircle? Boundary { get; init; }
    internal string Readiness { get; init; } = "";
}

internal static class GameOverlayPresentation
{
    internal static bool ShouldShow(bool enabled, bool sourceAvailable, bool foreground, bool editing, bool paused) => enabled && sourceAvailable && foreground && !editing && !paused;
    internal static bool ShouldResume(bool wasUnavailable, bool blocked, bool captureRunning, bool sameTargetRestored, bool foreground)
        => wasUnavailable && !blocked && !captureRunning && sameTargetRestored && foreground;
    internal static void Validate(double scale, double opacity, OverlayCorner corner)
    {
        if (!double.IsFinite(scale) || scale is < .8 or > 1.6 || !double.IsFinite(opacity) || opacity is < .55 or > 1 || !Enum.IsDefined(corner))
            throw new ArgumentException("叠加缩放须为 0.8–1.6，透明度须为 0.55–1，位置须有效。");
    }
    internal static Rect FieldBounds(double width, double height, double scale, int lines = 1)
    {
        double size = Math.Min(scale * height / 1000, width * .39 / 334);
        return new((width - size * 334) / 2, height * .149, size * 334, size * (lines > 1 ? 83 : 62));
    }
    internal static Rect RouteBounds(double width, double height, double scale, int count)
    {
        var size = Math.Min(scale * Math.Clamp(height / 980, .9, 1.32),
            Math.Min(width * .49 / 444, height * .60 / (216 + 28 * count)));
        var h = size * (216 + 28*count);
        return new(width*.035, height*.86-h, 444*size, h);
    }
    internal static NormalizedRect RiteSpace(RiteArea area) => area switch
    {
        RiteArea.Slots => new(.053, .439, .373, .228),
        RiteArea.Vessel => new(.484, .723, .453, .184),
        _ => default
    };

    internal static Rect RiteBounds(double width, double height, double scale, GameOverlayCard card)
    {
        if (card.Rite?.Area is not (RiteArea.Slots or RiteArea.Vessel))
            return card.DetailBottom >= .913 ? Rect.Empty :
                CardBounds(width, height, scale, OverlayCorner.RightTop, card.Placement, card.DetailBottom);
        var space = RiteSpace(card.Rite.Area);
        var size = Math.Min(scale * height / 960, Math.Min(space.Width * width / 550, space.Height * height / 168));
        int rows = card.Rite.Cells.Length > 0 ? 168 : card.Rite.Next.Length > 0 ? 130 : card.Rite.Reason.Length > 0 ? 102 : 52;
        return new(space.X * width, (space.Y + space.Height / 2) * height - rows * .5 * size, 550 * size, rows * size);
    }

    internal static Rect CardBounds(double width, double height, double scale, OverlayCorner corner, OverlayPlacement placement = OverlayPlacement.Corner, double? detailBottom = null)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0) return Rect.Empty;
        Validate(scale, 1, corner);
        if (placement == OverlayPlacement.Field) return FieldBounds(width, height, scale);
        if (placement is OverlayPlacement.RelicDetail or OverlayPlacement.RelicCandidate)
        {
            // Leave native captions above and the controls below unobstructed on the supported layout.
            var candidate = placement == OverlayPlacement.RelicCandidate;
            var top = detailBottom is { } bottom && double.IsFinite(bottom) && bottom is >= .69 and <= .915
                ? Math.Max(.855, bottom + .006) : .875;
            return new(width * (candidate ? .5625 : .125), height * Math.Min(top, .919), width * (candidate ? .36 : .30), height * Math.Max(0, .919 - top));
        }
        var margin = Math.Min(20, Math.Min(width, height) * .04);
        var cardWidth = Math.Min(360 * scale, width - margin * 2);
        var cardHeight = Math.Min(174 * scale, height - margin * 2);
        // The game's map occupies the right panel and comparison details use both upper columns.
        if (placement == OverlayPlacement.Map)
            return new(margin, Math.Max(margin, height - cardHeight - Math.Min(80, height * .1)), Math.Min(cardWidth, width * .51), cardHeight);
        if (placement == OverlayPlacement.Equipment)
            return new((width - cardWidth) / 2, Math.Max(margin, height - cardHeight - Math.Min(70, height * .08)), cardWidth, cardHeight);
        var x = corner is OverlayCorner.LeftTop or OverlayCorner.LeftBottom ? margin : width - cardWidth - margin;
        var y = corner is OverlayCorner.LeftBottom or OverlayCorner.RightBottom ? height - cardHeight - margin : Math.Min(Math.Max(96 * scale, height * .102), height - cardHeight - margin);
        return new(x, Math.Max(margin, y), cardWidth, cardHeight);
    }
}
