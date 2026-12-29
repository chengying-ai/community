using System;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Chengying
{
    // 仅负责展示运行管理器传入的快照，不在界面内轮询、计时或修改进程。
    internal sealed class Dashboard : Grid
    {
        private static readonly Brush Paper = Ink("#F4F2ED"), Gold = Ink("#F2BE4A"),
            Muted = Ink("#B5BAC3"), Edge = Ink("#34373C");
        private readonly TextBlock verb = Caption("", 31, Paper, true),
            timer = Caption("", 17, Muted), state = Caption("", 15, Gold),
            release = Caption("", 14, Muted), connection = Caption("", 14, Paper);
        private readonly TextBlock[] data = new TextBlock[4], units = new TextBlock[4];
        private readonly Ellipse led = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 8, 0) };
        private readonly Path powerSymbol = Outline("M16,2 V15 M9,6 A12.5,12.5 0 1 0 23,6", 42, 43);
        private readonly Button power = new Button(), setup = new Button();
        private readonly Marks scale = new Marks();

        private static Brush Ink(string hex)
        {
            Brush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        private static RadialGradientBrush Glow(string inner, string outer, double x, double y, double radius)
        {
            var g = new RadialGradientBrush((Color)ColorConverter.ConvertFromString(inner),
                (Color)ColorConverter.ConvertFromString(outer));
            g.Center = g.GradientOrigin = new Point(x, y);
            g.RadiusX = g.RadiusY = radius;
            g.Freeze();
            return g;
        }

        private static TextBlock Caption(string text, double size, Brush brush, bool bold = false)
        {
            return new TextBlock
            {
                Text = text, FontSize = size, Foreground = brush, VerticalAlignment = VerticalAlignment.Center,
                FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI, Microsoft YaHei"),
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal
            };
        }

        private static Path Outline(string d, double width, double height)
        {
            return new Path
            {
                Data = Geometry.Parse(d), Stretch = Stretch.Fill, Stroke = Paper,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round, Width = width, Height = height,
                StrokeThickness = width > 30 ? 2.2 : 1.5
            };
        }

        private static StackPanel Row(params UIElement[] cells)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var cell in cells) line.Children.Add(cell);
            return line;
        }

        // 使用原生按钮保留键盘焦点、空格激活和辅助功能。悬停与按下只改变表面。
        private static void Wire(Button button, Border face, Action action)
        {
            button.Template = new ControlTemplate(typeof(Button))
            {
                VisualTree = new FrameworkElementFactory(typeof(ContentPresenter))
            };
            button.Content = face;
            button.Cursor = Cursors.Hand;
            button.Click += delegate { action(); };
            var normal = face.BorderBrush;
            Action highlight = delegate
            {
                face.BorderBrush = button.IsKeyboardFocused ? Gold : button.IsMouseOver ? Muted : normal;
            };
            button.MouseEnter += delegate { highlight(); };
            button.MouseLeave += delegate { highlight(); face.Opacity = 1; };
            button.GotKeyboardFocus += delegate { highlight(); };
            button.LostKeyboardFocus += delegate { highlight(); };
            button.PreviewMouseLeftButtonDown += delegate { face.Opacity = .76; };
            button.LostMouseCapture += delegate { face.Opacity = 1; };
            button.PreviewMouseLeftButtonUp += delegate { face.Opacity = 1; };
        }

        public Dashboard(Action onPower, Action onSetup)
        {
            Background = Glow("#24282D", "#0A0B0D", .5, .43, .63);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Auto);
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var heading = new Grid();
            var logo = new Image { Width = 36, Height = 36, Margin = new Thickness(0, 0, 12, 0) };
            using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png"))
            {
                if (source != null)
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = source;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    logo.Source = bitmap;
                }
            }
            RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
            var title = Caption("承影直播伴侣优化插件", 17, Paper, true);
            heading.Children.Add(Row(logo, title));
            setup.HorizontalAlignment = HorizontalAlignment.Right;
            setup.VerticalAlignment = VerticalAlignment.Center;
            setup.ToolTip = "选择直播伴侣的启动程序";
            AutomationProperties.SetName(setup, "连接设置");
            Wire(setup, new Border
            {
                CornerRadius = new CornerRadius(6), Background = Ink("#15171B"),
                BorderBrush = Ink("#484D56"), BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 7, 12, 7), Child = Caption("连接设置", 13, Paper)
            }, onSetup);
            heading.Children.Add(setup);
            Children.Add(heading);

            var dial = new Viewbox
            {
                Stretch = Stretch.Uniform, Child = CreateDial(onPower),
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
            };
            SetRow(dial, 1);
            Children.Add(dial);

            var footer = new StackPanel();
            var device = new Grid();
            var display = Outline("M4,4 H20 Q22,4 22,6 V15 Q22,17 20,17 H4 Q2,17 2,15 V6 Q2,4 4,4 Z M8,21 H16 M12,17 V21", 20, 17);
            display.Margin = new Thickness(0, 0, 10, 0);
            release.Margin = new Thickness(10, 0, 0, 0);
            release.MaxWidth = 132;
            release.TextTrimming = TextTrimming.CharacterEllipsis;
            device.Children.Add(Row(display, Caption("直播伴侣", 16, Paper), release));
            var connected = Row(new Ellipse { Width = 7, Height = 7, Fill = Muted, Margin = new Thickness(0, 0, 7, 0) }, connection);
            connected.HorizontalAlignment = HorizontalAlignment.Right;
            device.Children.Add(connected);
            footer.Children.Add(device);
            var divider = new Border { Height = 1, Background = Edge };
            footer.Children.Add(divider);
            var metrics = new Grid();
            string[] names = { "CPU", "GPU 3D", "GPU 编码", "私有内存" };
            for (int n = 0; n < names.Length; n++)
            {
                metrics.ColumnDefinitions.Add(new ColumnDefinition());
                var column = new StackPanel { HorizontalAlignment = n == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center };
                column.Children.Add(Caption(names[n], 13, Muted));
                data[n] = Caption("—", 26, Paper, true);
                units[n] = Caption("", 14, Muted);
                units[n].VerticalAlignment = VerticalAlignment.Bottom;
                units[n].Margin = new Thickness(4, 0, 0, 3);
                var number = Row(data[n], units[n]);
                column.Children.Add(new Viewbox
                {
                    Child = number, StretchDirection = StretchDirection.DownOnly,
                    Margin = new Thickness(0, 5, 0, 0), HorizontalAlignment = HorizontalAlignment.Left
                });
                var cell = new Border
                {
                    BorderBrush = Edge, BorderThickness = new Thickness(n == 0 ? 0 : 1, 0, 0, 0),
                    Padding = new Thickness(n == 0 ? 0 : 6, 0, 5, 0), Child = column
                };
                SetColumn(cell, n);
                metrics.Children.Add(cell);
            }
            footer.Children.Add(metrics);
            var note = Caption("仅在本机运行，退出插件后恢复临时调整。", 13, Muted);
            note.Margin = new Thickness(0, 17, 0, 0);
            footer.Children.Add(note);
            SetRow(footer, 2);
            Children.Add(footer);
            SizeChanged += delegate
            {
                double inset = Math.Round(Math.Min(ActualWidth * .087, (ActualWidth - 318) / 2));
                double side = Math.Max(12, inset);
                double h = Math.Max(420, ActualHeight-235);
                heading.Margin = new Thickness(side, 0, side, 0);
                heading.Height = Math.Max(57,Math.Round(h * .11));
                dial.Margin = new Thickness(side, 4, side, 6);
                footer.Margin = new Thickness(side, 0, side, 10);
                divider.Margin = new Thickness(0, h * .018, 0, h * .018);
                note.Visibility = Visibility.Collapsed;
                title.FontSize = ActualWidth < 460 ? 16 : 17;
                for (int n = 0; n < 4; n++) data[n].FontSize = Math.Max(20, Math.Min(30, ActualWidth * .047));
            };
            Update(false, TimeSpan.Zero, null, false, null, null, null, null);
        }

        private Grid CreateDial(Action onPower)
        {
            var dial = new Grid { Width = 440, Height = 440 };
            AddRing(dial, 420, Glow("#010203", "#00010203", .5, .54, .5), null);
            AddRing(dial, 365, Glow("#37393E", "#101215", .25, -.12, .95), Ink("#363A40"));
            AddRing(dial, 343, Glow("#2E3136", "#090B0D", .5, .02, .96), Ink("#07080A"));
            AddRing(dial, 325, Ink("#101215"), Ink("#16191C"));
            dial.Children.Add(scale);
            var inner = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
            };
            inner.Children.Add(powerSymbol);
            verb.HorizontalAlignment = timer.HorizontalAlignment = HorizontalAlignment.Center;
            verb.Margin = new Thickness(0, 15, 0, 0);
            timer.Margin = new Thickness(0, 8, 0, 0);
            timer.FontFamily = new FontFamily("Consolas");
            inner.Children.Add(verb);
            inner.Children.Add(timer);
            power.HorizontalAlignment = HorizontalAlignment.Center;
            power.VerticalAlignment = VerticalAlignment.Center;
            Wire(power, new Border
            {
                Width = 317, Height = 317, CornerRadius = new CornerRadius(159),
                Background = Glow("#34383E", "#16191D", .36, -.15, .98),
                BorderBrush = new LinearGradientBrush(Color.FromRgb(69, 73, 79), Color.FromRgb(15, 18, 21), 90),
                BorderThickness = new Thickness(1.6), Child = inner
            }, onPower);
            dial.Children.Add(power);
            var status = Row(led, state);
            status.HorizontalAlignment = HorizontalAlignment.Center;
            status.VerticalAlignment = VerticalAlignment.Bottom;
            status.Margin = new Thickness(0, 0, 0, 3);
            dial.Children.Add(status);
            return dial;
        }

        private static void AddRing(Grid parent, double size, Brush fill, Brush rim)
        {
            parent.Children.Add(new Ellipse { Width = size, Height = size, Fill = fill, Stroke = rim });
        }

        private sealed class Marks : FrameworkElement
        {
            private bool active;
            public void SetActive(bool value)
            {
                if (active == value) return;
                active = value;
                InvalidateVisual();
            }

            private static Point At(int index, double radius)
            {
                double angle = (-150 + 2.5 * index) * Math.PI / 180;
                return new Point(220 + Math.Sin(angle) * radius, 220 - Math.Cos(angle) * radius);
            }

            protected override void OnRender(DrawingContext dc)
            {
                var major = new Pen(active ? Gold : Ink("#9299A3"), 2);
                var minor = new Pen(active ? Ink("#866829") : Ink("#4C535F"), 1.4);
                var mid = new Pen(active ? Ink("#C59B3E") : Ink("#757D87"), 1.4);
                var arc = new StreamGeometry();
                using (var g = arc.Open())
                {
                    g.BeginFigure(At(0, 212), false, false);
                    g.ArcTo(At(120, 212), new Size(212, 212), 0, true, SweepDirection.Clockwise, true, false);
                }
                dc.DrawGeometry(null, minor, arc);
                for (int i = 0; i <= 120; i++)
                {
                    bool large = i % 10 == 0, medium = i % 5 == 0;
                    dc.DrawLine(large ? major : medium ? mid : minor, At(i, 205),
                        At(i, large ? 188 : medium ? 193 : 198));
                }
                dc.DrawEllipse(major.Brush, null, At(60, 212), 3.7, 3.7);
            }
        }

        private void Metric(int n, double? value, string suffix, string format)
        {
            bool valid = value.HasValue && !Double.IsNaN(value.Value) && !Double.IsInfinity(value.Value) && value >= 0;
            data[n].Text = valid ? value.Value.ToString(format, CultureInfo.InvariantCulture) : "—";
            units[n].Text = valid ? suffix : "";
        }

        public void Update(bool enabled, TimeSpan elapsed, string version, bool connected,
            double? cpu, double? gpu3d, double? gpuEncode, double? privateMb, string detail=null)
        {
            if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
            scale.SetActive(enabled);
            powerSymbol.Stroke = enabled ? Gold : Muted;
            verb.Text = detail=="仅管理 AI" ? "完整模式" : enabled ? "暂停优化" : "开启优化";
            AutomationProperties.SetName(power, verb.Text);
            state.Text = detail=="仅管理 AI"?detail:!enabled ? "已暂停" : connected ? (detail??"运行中") : "等待伴侣";
            state.Foreground = led.Fill = enabled ? Gold : Muted;
            timer.Text = String.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}",
                (long)elapsed.TotalHours, elapsed.Minutes, elapsed.Seconds);
            release.Text = String.IsNullOrWhiteSpace(version) ? "—" : version;
            connection.Text = connected ? "已连接" : "未连接";
            Metric(0, connected ? cpu : null, "%", "0.0");
            Metric(1, connected ? gpu3d : null, "%", "0.0");
            Metric(2, connected ? gpuEncode : null, "%", "0.0");
            if (privateMb >= 1024) Metric(3, connected ? privateMb / 1024 : null, "GB", "0.00");
            else Metric(3, connected ? privateMb : null, "MB", "0");
        }
    }
}
