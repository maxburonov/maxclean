using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace MaxClean
{
    static class Ui
    {
        public static readonly ResourceDictionary Styles = (ResourceDictionary)XamlReader.Load(Resource("Styles.xaml"));
        static Stream Resource(string n) => Assembly.GetExecutingAssembly().GetManifestResourceStream(n);

        public static Brush C(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex); b.Freeze(); return b; }
        public static readonly Brush Muted = C("#CCEDE0FF"), White = Brushes.White, Green = C("#87F0AB"), Orange = C("#FCD473"), Red = C("#FF8C9C"), Orchid = C("#F0ABFC");
        public static Brush Accent => (Brush)Styles["Accent"];

        public static readonly BitmapFrame Logo = BitmapFrame.Create(Resource("icon.png"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

        public static TextBlock Text(string s, double size = 14, Brush color = null, FontWeight? weight = null, bool wrap = false) => new TextBlock
        {
            Text = s, FontSize = size, Foreground = color ?? White, FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        };
        public static TextBlock Icon(string glyph, double size = 18, Brush color = null) => new TextBlock
        {
            Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = size, Foreground = color ?? C("#E9DFFF"),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        };
        public static Button Btn(string text, string style, Action click)
        {
            var b = new Button { Content = text, Style = (Style)Styles[style], VerticalAlignment = VerticalAlignment.Center };
            b.Click += (s, e) => click();
            return b;
        }
        public static T M<T>(this T e, double l, double t = 0, double r = 0, double b = 0) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }

        public static StackPanel V(params UIElement[] c) { var p = new StackPanel(); foreach (var x in c) if (x != null) p.Children.Add(x); return p; }
        public static StackPanel H(params UIElement[] c) { var p = V(c); p.Orientation = Orientation.Horizontal; return p; }

        /// Ustunlar: kenglik < 0 — qolgan joy, 0 — avto
        public static Grid Cols(params (double w, UIElement e)[] c)
        {
            var g = new Grid();
            for (int i = 0; i < c.Length; i++)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = c[i].w < 0 ? new GridLength(1, GridUnitType.Star) : c[i].w == 0 ? GridLength.Auto : new GridLength(c[i].w) });
                if (c[i].e == null) continue;
                Grid.SetColumn(c[i].e, i); g.Children.Add(c[i].e);
            }
            return g;
        }

        public static Border Card(UIElement child, double pad = 18, double radius = 20) => new Border
        {
            Child = child, Padding = new Thickness(pad), CornerRadius = new CornerRadius(radius), Background = (Brush)Styles["Glass"], BorderBrush = C("#33FFFFFF"), BorderThickness = new Thickness(1),
        };
        public static Border Badge(string glyph, double size = 40) => new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size * .28), Background = (Brush)Styles["Glass"], BorderBrush = C("#47FFFFFF"), BorderThickness = new Thickness(1), Child = Icon(glyph, size * .45),
        };
        public static ScrollViewer Scroll(UIElement c) => new ScrollViewer { Content = c, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Padding = new Thickness(0, 0, 10, 0) };

        public static Grid Bar(double fraction, double height = 6, Brush fill = null)
        {
            fraction = Math.Max(0, Math.Min(1, double.IsNaN(fraction) ? 0 : fraction));
            var g = new Grid { Height = height };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(fraction, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - fraction, GridUnitType.Star) });
            var bg = new Border { CornerRadius = new CornerRadius(height / 2), Background = C("#1FFFFFFF") }; Grid.SetColumnSpan(bg, 2);
            g.Children.Add(bg); g.Children.Add(new Border { CornerRadius = new CornerRadius(height / 2), Background = fill ?? Orchid });
            return g;
        }

        public static Brush Background()
        {
            var g = new DrawingGroup();
            var r = new RectangleGeometry(new Rect(0, 0, 100, 100));
            var lin = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            lin.GradientStops.Add(new GradientStop(Color.FromRgb(74, 26, 140), 0)); lin.GradientStops.Add(new GradientStop(Color.FromRgb(42, 15, 94), .5)); lin.GradientStops.Add(new GradientStop(Color.FromRgb(22, 8, 64), 1));
            var rad = new RadialGradientBrush(Color.FromArgb(230, 122, 46, 184), Color.FromArgb(0, 122, 46, 184)) { Center = new Point(1, 0), GradientOrigin = new Point(1, 0), RadiusX = .65, RadiusY = .9 };
            g.Children.Add(new GeometryDrawing(lin, null, r)); g.Children.Add(new GeometryDrawing(rad, null, r));
            // Har qayta chizishda gradient hisoblanmasin: kuchsiz videokartada aynan shu qotiradi
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) dc.DrawRectangle(new DrawingBrush(g) { Stretch = Stretch.Fill }, null, new Rect(0, 0, 960, 640));
            var bmp = new RenderTargetBitmap(960, 640, 96, 96, PixelFormats.Pbgra32); bmp.Render(v); bmp.Freeze();
            var br = new ImageBrush(bmp) { Stretch = Stretch.Fill }; br.Freeze(); return br;
        }
    }
}
