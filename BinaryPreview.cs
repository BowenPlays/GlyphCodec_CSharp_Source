using System.Text;

namespace GlyphScannerTest;

internal static class BinaryPreview
{
    internal static string Format(bool[] mask, int width, int height)
    {
        const int columns = 12, rows = 8;
        var text = new StringBuilder(rows * (columns + 1));
        for (int y = 0; y < rows; y++)
        {
            if (y > 0) text.Append('\n');
            for (int x = 0; x < columns; x++)
            {
                int x0 = x * width / columns, x1 = (x + 1) * width / columns;
                int y0 = y * height / rows, y1 = (y + 1) * height / rows;
                int count = 0;
                for (int j = y0; j < y1; j++)
                    for (int i = x0; i < x1; i++)
                        if (mask[j * width + i]) count++;
                text.Append(count * 2 >= (x1 - x0) * (y1 - y0) ? '1' : '0');
            }
        }
        return text.ToString();
    }
}
