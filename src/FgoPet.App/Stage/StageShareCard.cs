using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace FgoPet.App.Stage;

internal static class StageShareCard
{
    internal static bool Save(Window owner, bool letter, int entries)
    {
        var picker = new SaveFileDialog
        {
            Title = "保存匿名分享图",
            Filter = "PNG 图片|*.png",
            FileName = letter ? "私人信笺-分享" : "手记-分享",
            DefaultExt = ".png",
            AddExtension = true,
        };
        if (picker.ShowDialog(owner) != true) return false;
        using var file = File.Create(picker.FileName);
        Encode(letter, entries, file);
        return true;
    }

    internal static void Encode(bool letter, int entries, Stream output)
    {
        const int width = 640, height = 840;
        var paper = new SolidColorBrush(Color.FromRgb(255, 248, 233));
        var plum = new SolidColorBrush(Color.FromRgb(78, 38, 64));
        var brass = new SolidColorBrush(Color.FromRgb(194, 153, 85));
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRoundedRectangle(paper, new Pen(plum, 4), new Rect(10, 10, 620, 820), 22, 22);
            drawing.DrawRoundedRectangle(null, new Pen(brass, 1), new Rect(32, 32, 576, 776), 15, 15);
            Text("FGO Pet", 22, 91);
            Text(letter ? "桌边信笺" : "桌边手记", 48, 151);
            drawing.DrawLine(new Pen(brass, 2), new Point(111, 241), new Point(529, 241));
            Text(Math.Clamp(entries, 0, 9999).ToString(CultureInfo.InvariantCulture), 94, 318);
            Text(letter ? "条信笺往来" : "条手记", 27, 465);
            var stamp = letter ? "✧" : "◇";
            Text(stamp, 56, 590);
            Text("匿名分享图", 20, 733);

            void Text(string value, double size, double y)
            {
                var text = new FormattedText(value, CultureInfo.GetCultureInfo("zh-CN"),
                    FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), size, plum, 1.0);
                drawing.DrawText(text, new Point((width - text.Width) / 2, y));
            }
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(output);
    }
}
