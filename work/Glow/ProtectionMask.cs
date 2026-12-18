namespace CaptureOneGlow;

internal readonly record struct MaskPoint(double X, double Y);

internal readonly record struct MaskBrush(double DiameterPercent, double Hardness, double Opacity, bool Erase);

internal sealed record MaskStroke(MaskBrush Brush, MaskPoint[] Points);

internal enum MaskChange { Stroke, Invert, Clear }

internal readonly record struct MaskEdit(MaskChange Change, MaskStroke? Stroke = null);

internal sealed record ProtectionMask(MaskEdit[] Edits, bool BlocksEmission)
{
    internal RegionMask? Regions { get; init; }
}

internal sealed class ProtectionHistory
{
    private readonly List<MaskEdit> edits = [];
    private int position;
    private ProtectionMask? snapshot;
    private bool blocksEmission;

    internal bool BlocksEmission
    {
        get => blocksEmission;
        set
        {
            if (value == blocksEmission)
                return;
            blocksEmission = value;
            snapshot = null;
        }
    }

    internal bool CanUndo => position > 0;
    internal bool CanRedo => position < edits.Count;

    internal ProtectionMask? Snapshot()
    {
        if (snapshot != null)
            return snapshot;
        int first = position;
        while (first > 0 && edits[first - 1].Change != MaskChange.Clear)
            first--;
        if (first == position)
            return null;
        return snapshot = new ProtectionMask(edits.GetRange(first, position - first).ToArray(), blocksEmission);
    }

    internal void Add(MaskEdit edit)
    {
        edits.RemoveRange(position, edits.Count - position);
        edits.Add(edit);
        position++;
        snapshot = null;
    }

    internal bool Undo()
    {
        if (!CanUndo)
            return false;
        position--;
        snapshot = null;
        return true;
    }

    internal bool Redo()
    {
        if (!CanRedo)
            return false;
        position++;
        snapshot = null;
        return true;
    }
}

internal readonly record struct MaskBounds(int Left, int Top, int Right, int Bottom)
{
    internal bool Empty => Left >= Right || Top >= Bottom;
    internal int Width => Right - Left;
    internal int Height => Bottom - Top;

    internal MaskBounds Union(MaskBounds other) => Empty ? other : other.Empty ? this : new(
        Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));
}

internal static class MaskRaster
{
    internal static byte[]? Render(ProtectionMask? mask, int width, int height, int orientation = 1,
        CancellationToken cancellationToken = default, byte[]? baseline = null)
    {
        if (mask == null || mask.Edits.Length == 0)
            return null;
        int length = checked(width * height);
        var result = baseline ?? new byte[length];
        byte[]? coverage = null;
        foreach (var edit in mask.Edits)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (edit.Change == MaskChange.Invert)
            {
                for (int i = 0; i < length; i++)
                    result[i] = (byte)(255 - result[i]);
                continue;
            }
            if (edit.Stroke is not { Points.Length: > 0 } stroke)
                continue;

            coverage ??= new byte[length];
            var start = Unorient(stroke.Points[0], orientation);
            var bounds = Stamp(coverage, width, height, stroke.Brush, start, start, cancellationToken);
            for (int i = 1; i < stroke.Points.Length; i++)
            {
                var end = Unorient(stroke.Points[i], orientation);
                bounds = bounds.Union(Stamp(coverage, width, height, stroke.Brush, start, end, cancellationToken));
                start = end;
            }
            Blend(result, result, coverage, width, bounds, stroke.Brush, clearCoverage: true);
        }
        return result;
    }

    internal static MaskBounds Stamp(byte[] coverage, int width, int height, MaskBrush brush,
        MaskPoint start, MaskPoint end, CancellationToken cancellationToken = default)
    {
        double radius = Math.Max(0.5, brush.DiameterPercent * Math.Min(width, height) / 200);
        double x0 = start.X * width - 0.5;
        double y0 = start.Y * height - 0.5;
        double x1 = end.X * width - 0.5;
        double y1 = end.Y * height - 0.5;
        double dx = x1 - x0;
        double dy = y1 - y0;
        // Bound the search area for fast diagonal mouse movements.
        int segments = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) / (radius * 2)));
        double outer = radius + 0.5;
        double inner = Math.Max(0, radius * brush.Hardness - 0.5);
        var bounds = default(MaskBounds);
        for (int i = 0; i < segments; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double startFraction = i / (double)segments;
            double endFraction = (i + 1) / (double)segments;
            bounds = bounds.Union(StampSegment(coverage, width, height, x0 + dx * startFraction, y0 + dy * startFraction,
                x0 + dx * endFraction, y0 + dy * endFraction, inner, outer));
        }
        return bounds;
    }

    private static MaskBounds StampSegment(byte[] coverage, int width, int height,
        double x0, double y0, double x1, double y1, double inner, double outer)
    {
        int left = Math.Clamp((int)Math.Floor(Math.Min(x0, x1) - outer), 0, width);
        int top = Math.Clamp((int)Math.Floor(Math.Min(y0, y1) - outer), 0, height);
        int right = Math.Clamp((int)Math.Ceiling(Math.Max(x0, x1) + outer) + 1, 0, width);
        int bottom = Math.Clamp((int)Math.Ceiling(Math.Max(y0, y1) + outer) + 1, 0, height);
        double dx = x1 - x0;
        double dy = y1 - y0;
        double lengthSquared = dx * dx + dy * dy;
        double outerSquared = outer * outer;
        double innerSquared = inner * inner;
        double feather = 1 / (outer - inner);
        for (int y = top; y < bottom; y++)
        {
            int index = y * width + left;
            for (int x = left; x < right; x++, index++)
            {
                if (coverage[index] == 255)
                    continue;
                double t = lengthSquared > 0 ? Math.Clamp(((x - x0) * dx + (y - y0) * dy) / lengthSquared, 0, 1) : 0;
                double mx = x - x0 - t * dx;
                double my = y - y0 - t * dy;
                double distanceSquared = mx * mx + my * my;
                if (distanceSquared >= outerSquared)
                    continue;
                double amount = distanceSquared <= innerSquared ? 1 : (outer - Math.Sqrt(distanceSquared)) * feather;
                int value = (int)(255 * amount * amount * (3 - 2 * amount) + 0.5);
                coverage[index] = (byte)Math.Max(value, coverage[index]);
            }
        }
        return new MaskBounds(left, top, right, bottom);
    }

    internal static void Blend(byte[] target, byte[] baseline, byte[] coverage, int width, MaskBounds bounds,
        MaskBrush brush, bool clearCoverage = false)
    {
        for (int y = bounds.Top; y < bounds.Bottom; y++)
        {
            int index = y * width + bounds.Left;
            int end = index + bounds.Width;
            for (; index < end; index++)
            {
                if (coverage[index] == 0)
                    continue;
                // Apply opacity once per stroke, irrespective of how densely it was sampled.
                double amount = coverage[index] * brush.Opacity / 255;
                int current = baseline[index];
                double delta = brush.Erase ? -current * amount : (255 - current) * amount;
                target[index] = (byte)(current + delta + 0.5);
                if (clearCoverage)
                    coverage[index] = 0;
            }
        }
    }

    // Strokes use displayed coordinates. Map them back to stored samples for oriented TIFFs.
    private static MaskPoint Unorient(MaskPoint point, int orientation) => orientation switch
    {
        2 => new(1 - point.X, point.Y),
        3 => new(1 - point.X, 1 - point.Y),
        4 => new(point.X, 1 - point.Y),
        5 => new(point.Y, point.X),
        6 => new(point.Y, 1 - point.X),
        7 => new(1 - point.Y, 1 - point.X),
        8 => new(1 - point.Y, point.X),
        _ => point
    };
}
