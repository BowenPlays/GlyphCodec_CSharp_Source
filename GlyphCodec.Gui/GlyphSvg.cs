using System;
using System.Globalization;
using System.Text;
using GlyphScannerTest;

namespace GlyphCodecGui;

internal static class GlyphSvg
{
    private readonly record struct Point(int X, int Y);

    internal static void Write(string path, GlyphOutlineVerifier.Template glyph, string background)
    {
        int size = GlyphTexture.ExportSide;
        using var xml = System.Xml.XmlWriter.Create(path, new System.Xml.XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false), Indent = true
        });
        xml.WriteStartElement("svg", "http://www.w3.org/2000/svg");
        xml.WriteAttributeString("width", size.ToString(CultureInfo.InvariantCulture));
        xml.WriteAttributeString("height", size.ToString(CultureInfo.InvariantCulture));
        // Double-grid coordinates. Each source pixel is centred in its grid cell.
        xml.WriteAttributeString("viewBox", FormattableString.Invariant($"0 0 {2 * glyph.Side} {2 * glyph.Side}"));
        if (background != null)
        {
            xml.WriteStartElement("rect");
            xml.WriteAttributeString("width", "100%");
            xml.WriteAttributeString("height", "100%");
            xml.WriteAttributeString("fill", background);
            xml.WriteEndElement();
        }
        xml.WriteStartElement("path");
        xml.WriteAttributeString("fill", "#FFFFFF");
        xml.WriteAttributeString("fill-rule", "evenodd");
        xml.WriteAttributeString("d", Outline(glyph.Pixels, glyph.Side));
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    // Trace the very same half-coverage marching-squares edges used by GlyphTexture.
    // Disconnected strokes stay separate at saddles; even-odd fill preserves holes.
    internal static string Outline(bool[] pixels, int n)
    {
        var graph = new Dictionary<Point, List<Point>>();
        void Add(Point a, Point b)
        {
            if (!graph.TryGetValue(a, out var from)) graph[a] = from = new List<Point>(2);
            if (!graph.TryGetValue(b, out var to)) graph[b] = to = new List<Point>(2);
            from.Add(b);
            to.Add(a);
        }
        bool Pixel(int x, int y) => x >= 0 && y >= 0 && x < n && y < n && pixels[y * n + x];
        for (int y = -1; y < n; y++)
        for (int x = -1; x < n; x++)
        {
            int c = (Pixel(x,y) ? 1 : 0) | (Pixel(x+1,y) ? 2 : 0)
                  | (Pixel(x,y+1) ? 4 : 0) | (Pixel(x+1,y+1) ? 8 : 0);
            if (c == 0 || c == 15) continue;
            int u = 2*x+1, v = 2*y+1;
            Point top = new(u+1,v), bottom = new(u+1,v+2), left = new(u,v+1), right = new(u+2,v+1);
            switch (c)
            {
                case 1: case 14: Add(top,left); break;
                case 2: case 13: Add(top,right); break;
                case 3: case 12: Add(left,right); break;
                case 4: case 11: Add(left,bottom); break;
                case 5: case 10: Add(top,bottom); break;
                case 6: Add(top,right); Add(left,bottom); break;
                case 7: case 8: Add(right,bottom); break;
                case 9: Add(top,left); Add(right,bottom); break;
            }
        }
        var visited = new HashSet<Point>();
        var path = new StringBuilder();
        foreach (Point start in graph.Keys)
        {
            if (!visited.Add(start)) continue;
            var loop = new List<Point> {start};
            Point prev = start, next = graph[start][0];
            while (next != start)
            {
                if (!visited.Add(next) || graph[next].Count != 2)
                    throw new InvalidDataException("The glyph outline is not a closed contour.");
                loop.Add(next);
                Point step = graph[next][0] == prev ? graph[next][1] : graph[next][0];
                prev = next;
                next = step;
            }

            bool first = true;
            for (int i = 0; i < loop.Count; i++)
            {
                Point a=loop[(i+loop.Count-1)%loop.Count], b=loop[i], c=loop[(i+1)%loop.Count];
                if ((b.X-a.X)*(c.Y-b.Y) == (b.Y-a.Y)*(c.X-b.X)) continue;
                path.Append(first ? 'M' : 'L');
                path.Append(b.X.ToString(CultureInfo.InvariantCulture)).Append(' ')
                    .Append(b.Y.ToString(CultureInfo.InvariantCulture));
                first = false;
            }
            if (!first) path.Append('Z');
        }
        return path.ToString();
    }
}
