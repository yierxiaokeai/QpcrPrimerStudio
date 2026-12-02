using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QpcrPrimerStudio.Desktop;

internal static class PasteHoverChecks
{
    internal static void Run(MainWindow owner, Action<Window, string> capture, Action<bool, string> check)
    {
        var vm = (MainViewModel)owner.DataContext;
        // Drive the template's actual hover property on the off-screen window without moving the desktop pointer.
        var changeHover = typeof(MouseDevice).GetMethod("ChangeMouseOver", BindingFlags.Instance | BindingFlags.NonPublic)!;
        void Hover(IInputElement? element) => changeHover.Invoke(Mouse.PrimaryDevice, [element, Environment.TickCount]);
        void Inspect()
        {
            var dialog = new PasteDirectionWindow(SequencePasteKind.Template) { Owner = owner, ShowInTaskbar = false,
                ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
            dialog.Show();
            try
            {
                var root = (FrameworkElement)dialog.Content;
                var theme = ((SolidColorBrush)dialog.Background).Color.R < 128 ? "dark" : "light";
                var defaultChoice = (Button)dialog.FindName("AsIs");
                dialog.UpdateLayout();
                dialog.Dispatcher.Invoke(DispatcherPriority.ContextIdle, () => { });
                FocusManager.SetFocusedElement(dialog, defaultChoice);
                foreach (var id in new[] { "AsIs", "Reverse", "Complement", "ReverseComplement" })
                {
                    var button = (Button)dialog.FindName(id);
                    var previous = Mouse.DirectlyOver;
                    Hover(button);
                    try
                    {
                        dialog.UpdateLayout();
                        dialog.Dispatcher.Invoke(DispatcherPriority.Render, () => { });
                        if (id == "AsIs") capture(dialog, $"paste-hover-{theme}.png");
                        int width = (int)Math.Ceiling(root.ActualWidth), height = (int)Math.Ceiling(root.ActualHeight);
                        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                        var surface = new DrawingVisual();
                        using (var dc = surface.RenderOpen())
                        {
                            dc.DrawRectangle(dialog.Background, null, new Rect(root.RenderSize));
                            dc.DrawRectangle(new VisualBrush(root), null, new Rect(root.RenderSize));
                        }
                        bitmap.Render(surface);
                        var pixels = new int[width * height];
                        bitmap.CopyPixels(pixels, width * 4, 0);
                        var labels = ((Panel)button.Content).Children.OfType<TextBlock>().ToArray();
                        check(button.IsMouseOver && defaultChoice.IsDefault && FocusManager.GetFocusedElement(dialog) == defaultChoice &&
                            labels.Length == 2, $"{theme} {id}: hovering keeps the default keyboard choice and its focus");
                        foreach (var label in labels)
                        {
                            var bounds = label.TransformToAncestor(root).TransformBounds(new Rect(label.RenderSize));
                            var faceX = (int)button.TranslatePoint(new Point(8, 0), root).X;
                            var face = pixels[(int)(bounds.Top + bounds.Height / 2) * width + faceX];
                            var ratios = new List<double>();
                            for (int y = (int)Math.Ceiling(bounds.Top); y < (int)bounds.Bottom; y++)
                                for (int x = (int)Math.Ceiling(bounds.Left); x < (int)bounds.Right; x++)
                                    ratios.Add(Contrast(pixels[y * width + x], face));
                            // Measure rendered glyph strokes rather than the declared brush (Fluent may blend either surface).
                            var contrast = ratios.OrderDescending().Skip(4).FirstOrDefault();
                            check(contrast >= 4.5, $"{theme} hovered {label.Text}: rendered stroke contrast {contrast:F2}:1");
                        }
                    }
                    finally { Hover(previous); }
                }
            }
            finally { dialog.Close(); }
        }
        Inspect();
        vm.ToggleThemeCommand.Execute(null);
        try { Inspect(); }
        finally { vm.ToggleThemeCommand.Execute(null); }
    }

    private static double Contrast(int a, int b)
    {
        static double Linear(int channel)
        {
            var n = (channel & 255) / 255d;
            return n <= .04045 ? n / 12.92 : Math.Pow((n + .055) / 1.055, 2.4);
        }
        static double Luminance(int rgb) => .2126 * Linear(rgb >> 16) + .7152 * Linear(rgb >> 8) + .0722 * Linear(rgb);
        var x = Luminance(a); var y = Luminance(b);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }
}
