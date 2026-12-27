using System.Globalization;
using System.Windows;
using System.Windows.Media;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LiveOverlay
{
    internal sealed partial class LiveOverlayDrawing
    {
        private static readonly Brush Lead = Palette.Brush("#FFD677");
        private static readonly Brush Trail = Palette.Brush("#A9E6F9");
        private static readonly Brush Ink = Palette.Brush("#101419");
        private static readonly Brush Quiet = Palette.Brush("#B1BBC4");

        private double TextHeight(string value, double size, double width, int lines)
        {
            if (value.Length == 0) return 0;
            var text = new FormattedText(value, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"), size, Palette.Text, VisualTreeHelper.GetDpi(this).PixelsPerDip)
                { MaxTextWidth = width, MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis };
            return Math.Ceiling(text.Height);
        }

        private void DrawInventoryAdvice(DrawingContext dc, GameOverlayCard card)
        {
            const double width = 486;
            var headline = TextHeight(card.Body, 21, width - 36, 2);
            var description = TextHeight(card.Detail, 16, width - 36, 4);
            var height = 54 + headline + (description > 0 ? description + 9 : 0);
            var scale = Math.Min(_scale * ActualHeight / 960,
                Math.Min(ActualWidth * .43 / width, ActualHeight * .35 / height));
            if (scale <= 0) return;
            var y = ActualHeight * .89 - height * scale;
            dc.PushTransform(new TranslateTransform((ActualWidth - width * scale) / 2, y));
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.PushOpacity(_opacity);
            dc.DrawRoundedRectangle(Ink, new Pen(Palette.Brush("#88706754"), .9), new(0, 0, width, height), 8, 8);
            dc.DrawRectangle(Lead, null, new(0, 14, 3, 40));
            dc.Pop();
            CardText(dc, card.Title, 18, 10, 14, width - 36, 1, Trail);
            CardText(dc, card.Body, 17, 36, 21, width - 36, 2, Lead);
            CardText(dc, card.Detail, 18, 45 + headline, 16, width - 36, 4, Palette.Text);
            dc.Pop(); dc.Pop();
        }

        internal bool MapOnly { get; init; }
        private void DrawItinerary(DrawingContext dc, GameOverlayCard card)
        {
            if (card.Boundary is { } area)
            {
                var panel = MapViewLandmarks.Panel;
                var c = new Point(area.Center.X * ActualWidth, area.Center.Y * ActualHeight);
                var radius = area.Radius * ActualWidth;
                dc.PushClip(new RectangleGeometry(new(panel.X * ActualWidth, panel.Y * ActualHeight, panel.Width * ActualWidth, panel.Height * ActualHeight)));
                dc.DrawEllipse(null, new Pen(Ink, 4), c, radius, radius);
                var ring = area.Manual ? Lead : area.Blue ? Trail : Brushes.White;
                dc.DrawEllipse(null, new Pen(ring, 2) { DashStyle = area.Manual ? DashStyles.Dash : DashStyles.DashDot }, c, radius, radius);
                dc.Pop();
            }
            if (MapOnly)
            {
                if (!_marks.IsDefaultOrEmpty)
                {
                    var scaleOnMap = ActualWidth / 1920d;
                    DrawPath(dc, scaleOnMap * 1.12);
                    if (_marks[0].Hidden) return;
                    var start = _marks[0].Point;
                    var origin = new Point(start.X * ActualWidth, start.Y * ActualHeight);
                    dc.DrawEllipse(Ink, new Pen(Lead, 3 * scaleOnMap), origin, 10 * scaleOnMap, 10 * scaleOnMap);
                    dc.DrawEllipse(Lead, null, origin, 4 * scaleOnMap, 4 * scaleOnMap);
                }
                return;
            }
            if (card.Coach is { } decision)
            {
                DrawCoach(dc, card, decision);
                return;
            }
            var route = card.Route!;
            var rect = GameOverlayPresentation.RouteBounds(ActualWidth, ActualHeight, _scale, route.Length);
            if (rect.Width < 120) return;
            double scale = rect.Width / 444;
            if (_geometry is { IsValid: true } && !_marks.IsDefaultOrEmpty) DrawPath(dc, scale);
            var detailHeight = TextHeight(card.Detail, 15, 410, 4);
            var trim = Math.Max(0, 79 - detailHeight);
            dc.PushTransform(new TranslateTransform(rect.X, rect.Y + trim * scale));
            dc.PushTransform(new ScaleTransform(scale, scale));
            var h = rect.Height / scale - trim;
            dc.PushOpacity(_opacity);
            dc.DrawRoundedRectangle(Ink, new Pen(Palette.Brush("#62534C39"), 1), new(0, 0, 444, h), 9, 9);
            dc.DrawRectangle(Lead, null, new(0, 15, 3, 45));
            dc.Pop();
            CardText(dc, card.Title, 18, 12, 15, 409, 1, Trail);
            CardText(dc, card.Body, 17, 37, 23, 410, 1, Lead);
            var dividerY = card.ExplainFirst ? 102 + detailHeight : 102;
            if (card.ExplainFirst) CardText(dc, card.Detail, 18, 72, 15, 410, 4, Palette.Text);
            CardText(dc, card.Readiness, 18, dividerY - 26, 14, 410, 1, card.ExplainFirst ? Trail : Palette.Text);
            dc.DrawLine(new(Quiet, .5), new(18, dividerY), new(426, dividerY));
            for (int i = 0; i < route.Length; i++)
            {
                var step = route[i];
                var color = i == 0 ? Lead : Trail;
                double y = dividerY + 8 + i * 28;
                dc.DrawEllipse(color, null, new(29, y + 11), 9.5, 9.5);
                CardText(dc, (i + 1).ToString(CultureInfo.InvariantCulture), 25.4, y + 1.5, 13, 15, 1, Ink);
                CardText(dc, step.Name, 50, y, 15, 121, 1, i == 0 ? Lead : Palette.Text);
                CardText(dc, step.Action, 179, y, 15, 244, 1, i == 0 ? Lead : Quiet);
            }
            if (!card.ExplainFirst)
            {
                var divider = h + trim - 102;
                dc.DrawLine(new(Quiet, .5), new(18, divider), new(426, divider));
                CardText(dc, card.Detail, 18, divider + 9, 15, 410, 4, Palette.Text);
            }
            dc.Pop(); dc.Pop();
        }

        private void DrawCoach(DrawingContext dc, GameOverlayCard card, CoachDecision decision)
        {
            var area = GameOverlayPresentation.RouteBounds(ActualWidth, ActualHeight, _scale, 0);
            if (area.Width < 120) return;
            var scale = area.Width / 444;
            if (_geometry is { IsValid: true } && !_marks.IsDefaultOrEmpty) DrawPath(dc, scale);
            var color = decision.Priority == CoachPriority.Meeting ? Trail : Lead;
            var headline = TextHeight(card.Body, 21, 406, 2);
            var detail = TextHeight(card.Detail, 16, 406, 3);
            var height = 50 + headline + (detail > 0 ? 7 + detail : 0);
            dc.PushTransform(new TranslateTransform(area.Left, area.Bottom - height * scale));
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.PushOpacity(_opacity);
            dc.DrawRoundedRectangle(Ink, new Pen(Palette.Line, 1), new(0, 0, 444, height), 8, 8);
            dc.DrawRectangle(color, null, new(0, 15, 3, height - 30));
            dc.Pop();
            CardText(dc, card.Title, 17, 10, 14, 406, 1, Quiet);
            CardText(dc, card.Body, 17, 33, 21, 406, 2, color);
            if (detail > 0) CardText(dc, card.Detail, 17, 40 + headline, 16, 406, 3, Palette.Text);
            dc.Pop(); dc.Pop();
        }

        private void DrawPath(DrawingContext dc, double size)
        {
            Point P(NormalizedPoint point) => new(point.X * ActualWidth, point.Y * ActualHeight);
            var panel = MapViewLandmarks.Panel;
            var area = new Rect(panel.X * ActualWidth, panel.Y * ActualHeight, panel.Width * ActualWidth, panel.Height * ActualHeight);
            dc.PushClip(new RectangleGeometry(area));
            var points = _marks.Select(m => P(m.Point)).ToArray();
            for (int i = 1; i < points.Length; i++)
            {
                if (_marks[i - 1].Hidden || _marks[i].LandmarkOnly) continue;
                var segment = MapCalibration.Clip(_marks[i - 1].Point, _marks[i].Point, panel);
                if (segment is null) continue;
                var start = P(segment.Start);
                var end = P(segment.End);
                var direction = end - start;
                var length = direction.Length;
                if (length < .5) continue;
                direction.Normalize();
                var normal = new Vector(-direction.Y, direction.X);
                var tint = i == 1 ? Lead : Trail;
                var line = new Pen(tint, (i == 1 ? 3.5 : 2.2) * size);
                if (i > 1) line.DashStyle = new DashStyle([3, 2], 0);
                dc.DrawLine(new Pen(Palette.Brush("#CB101719"), (i == 1 ? 7 : 5) * size), start, end);
                dc.DrawLine(line, start, end);
                if (length < 27 * size) continue;
                var tip = start + direction * (length * .61);
                var wing = tip - direction * (8 * size);
                foreach (int side in new[] { 1, -1 })
                {
                    var tail = wing + normal * (side * 6 * size);
                    dc.DrawLine(new Pen(Ink, 5 * size), tip, tail);
                    dc.DrawLine(new Pen(tint, 2.8 * size), tip, tail);
                }
            }
            // Place labels outside the original icon when possible. Never overlap
            // another stop's label. A compact ordinal remains as a fallback.
            var busy = new List<Rect>();
            // Keep the index of each missing stop on the edge where
            // its preceding leg exits. Only the first stop has a chevron.
            // During a preview the reference is the viewport, never a
            // remembered player location.
            for (int i = 1; i < points.Length; i++)
            {
                if (_marks[i].LandmarkOnly || area.Contains(points[i])) continue;
                var prior = _marks[i - 1];
                var origin = !prior.Hidden && panel.Contains(prior.Point) ? prior.Point : panel.Center;
                if (MapCalibration.Clip(origin, _marks[i].Point, panel) is not { } edge) continue;
                var end = P(edge.End);
                var v = points[i] - P(origin);
                if (v.Length < .1) continue;
                v.Normalize();
                var tint = i == 1 ? Lead : Trail;
                if (i == 1)
                {
                    var normal = new Vector(-v.Y, v.X);
                    var tip = end - v * 3 * size;
                    foreach (int side in new[] { -1, 1 })
                    {
                        var tail = tip - v * (12 * size) + normal * (side * 9 * size);
                        dc.DrawLine(new Pen(Ink, 8 * size), tail, tip);
                        dc.DrawLine(new Pen(tint, 4 * size), tail, tip);
                    }
                }
                if (area.Width < 30 * size || area.Height < 30 * size) continue;
                var center = end - v * ((i == 1 ? 32 : 16) * size);
                bool vertical = Math.Min(Math.Abs(end.X - area.Left), Math.Abs(end.X - area.Right)) < .1;
                foreach (var offset in new[] { 0, 30, -30, 60, -60, 90, -90 })
                {
                    double x = center.X + (vertical ? 0 : offset * size);
                    double y = center.Y + (vertical ? offset * size : 0);
                    var label = new Rect(Math.Clamp(x - 13 * size, area.Left + size, area.Right - 27 * size),
                        Math.Clamp(y - 13 * size, area.Top + size, area.Bottom - 27 * size), 26 * size, 26 * size);
                    if (busy.Any(label.IntersectsWith) || points.Any(p => area.Contains(p) && Rect.Inflate(label, 8 * size, 8 * size).Contains(p))) continue;
                    dc.DrawRoundedRectangle(Ink, new Pen(tint, 2 * size), label, 7 * size, 7 * size);
                    CardText(dc, i.ToString(CultureInfo.InvariantCulture), label.X + 8 * size, label.Y + 2 * size,
                        15 * size, label.Width, 1, tint);
                    busy.Add(label);
                    break;
                }
            }
            for (int i = 1; i < points.Length; i++)
            {
                var point = points[i];
                if (!area.Contains(point)) continue;
                var landmark = _marks[i].LandmarkOnly;
                var meeting = _marks[i].Meeting;
                var tint = meeting ? Trail : landmark ? Quiet : i == 1 ? Lead : Trail;
                if (meeting)
                {
                    var pole = new Point(point.X - 7 * size, point.Y - 4 * size);
                    var top = new Point(pole.X, pole.Y - 27 * size);
                    dc.DrawLine(new Pen(Ink, 6 * size), pole, top);
                    dc.DrawLine(new Pen(Trail, 3 * size), pole, top);
                    var flag = new StreamGeometry();
                    using (var path = flag.Open())
                    {
                        path.BeginFigure(top, true, true);
                        path.LineTo(new(top.X + 22 * size, top.Y + 7 * size), true, false);
                        path.LineTo(new(top.X, top.Y + 15 * size), true, false);
                    }
                    dc.DrawGeometry(Trail, new Pen(Ink, size), flag);
                }
                var r = (i == 1 && !landmark ? 10 : 8) * size;
                if (i == 1 && !landmark)
                {
                    // Emphasize the live stop without covering the original icon.
                    dc.DrawEllipse(null, new Pen(Palette.Brush("#44FFD677"), 5 * size), point, r + 4 * size, r + 4 * size);
                }
                dc.DrawEllipse(null, new Pen(Ink, 5 * size), point, r, r);
                dc.DrawEllipse(null, new Pen(tint, 2.5 * size), point, r, r);
                var label = (landmark ? "" : i.ToString(CultureInfo.InvariantCulture) + "  ") + _marks[i].Name;
                var width = ((landmark ? 17 : 32) + 14 * _marks[i].Name.Length) * size;
                double height = 25 * size;
                var dx = 16 * size;
                var boxes = new[]{
                    new Rect(point.X+dx,point.Y-height*.5,width,height),
                    new Rect(point.X-dx-width,point.Y-height*.5,width,height),
                    new Rect(point.X-width*.5,point.Y-height-dx,width,height),
                    new Rect(point.X-width*.5,point.Y+dx,width,height)
                };
                bool CrossesLine(Rect box)
                {
                    for (int j = 1; j < points.Length; j++)
                    {
                        if (_marks[j].LandmarkOnly || _marks[j - 1].Hidden) continue;
                        var v = points[j] - points[j - 1];
                        var length = v.LengthSquared;
                        if (length < 1) continue;
                        var centre = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
                        var t = Math.Clamp(Vector.Multiply(centre - points[j - 1], v) / length, 0, 1);
                        if (Rect.Inflate(box, 4 * size, 4 * size).Contains(points[j - 1] + t * v)) return true;
                    }
                    return false;
                }
                var box = boxes.Where(b => area.Contains(b) && busy.All(old => !b.IntersectsWith(old))
                    && points.All(p => !Rect.Inflate(b, r, r).Contains(p))).OrderBy(CrossesLine).FirstOrDefault();
                if (box.Width <= 0)
                {
                    if (landmark) continue;
                    box = new Rect(point.X - height / 2, point.Y - height / 2, height, height);
                    label = i.ToString(CultureInfo.InvariantCulture);
                }
                busy.Add(box);
                dc.DrawRoundedRectangle(Ink, new Pen(tint, 1.2 * size), box, 5 * size, 5 * size);
                CardText(dc, label, box.X + 8 * size, box.Y + 2 * size, 14 * size, box.Width - 10 * size, 1, tint);
            }
            dc.Pop();
        }
    }
}
