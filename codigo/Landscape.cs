using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Brisa
{
    internal static class Landscape
    {
        public static void AddForest(Canvas canvas)
        {
            var random = new Random(123);
            Ridge(canvas, random, "#347F7E", 282, 456, 91, 104, 17);
            Ridge(canvas, random, "#1B6467", 678, 824, 109, 80, 28);
            Ridge(canvas, random, "#1B6467", 244, 399, 99, 117, 26);
            Ridge(canvas, random, "#124F55", 713, 830, 122, 99, 49);
            Ridge(canvas, random, "#0C414C", 755, 834, 140, 117, 78);
        }

        private static void Ridge(Canvas canvas, Random random, string color, int x1, int x2, double y1, double y2, double max)
        {
            var shapes = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (var g = shapes.Open())
            {
                for (double x = x1; x < x2; x += 2 + random.NextDouble() * max / 8)
                {
                    double t = (x - x1) / (x2 - x1);
                    double y = y1 + (y2 - y1) * t;
                    double h = (0.27 + 0.79 * random.NextDouble()) * max * (0.35 + 0.65 * (y1 < y2 ? 1 - t : t));
                    double width = h * (0.12 + random.NextDouble() * 0.077);
                    g.BeginFigure(new Point(x, y - h), true, true);
                    for (int k = 1; k <= 6; k++)
                    {
                        double z = y - h + h * (k + 1) / 7;
                        g.LineTo(new Point(x + width * k / 6, z), true, false);
                        g.LineTo(new Point(x + width * k / 12, z - h / 21), true, false);
                    }
                    for (int k = 6; k >= 1; k--)
                    {
                        double z = y - h + h * (k + 1) / 7;
                        g.LineTo(new Point(x - width * k / 12, z - h / 21), true, false);
                        g.LineTo(new Point(x - width * k / 6, z), true, false);
                    }
                }
            }
            shapes.Freeze();
            canvas.Children.Add(new Path { Data = shapes, Fill = (Brush)new BrushConverter().ConvertFromString(color) });
        }
    }
}
