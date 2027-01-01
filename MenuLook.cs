using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Divi;

/// <summary>Divi's right click menus: in the theme, the colour and the transparency of the taskbar, like the boxes.</summary>
internal static class MenuLook
{
    private const double Room = 14; // For the shadow, around what is drawn.

    private const string Space = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";
    private static readonly ControlTemplate Whole = (ControlTemplate)XamlReader.Parse($$"""
        <ControlTemplate {{Space}} TargetType='ContextMenu'>
          <Grid Margin='{{Room}}'>
            <ContentPresenter Content='{TemplateBinding Tag}' />
            <ItemsPresenter Margin='7' KeyboardNavigation.DirectionalNavigation='Cycle' />
          </Grid>
        </ControlTemplate>
        """);
    private static readonly Style Item = (Style)XamlReader.Parse($$"""
        <Style {{Space}} TargetType='MenuItem'>
          <Setter Property='Foreground' Value='White' />
          <Setter Property='Template'><Setter.Value>
            <ControlTemplate TargetType='MenuItem'>
              <Border x:Name='Row' Background='Transparent' CornerRadius='{DynamicResource Corner}' Padding='13,8,22,8' MinWidth='172'>
                <DockPanel>
                  <TextBlock x:Name='Tick' DockPanel.Dock='Right' Text='&#x2713;' Margin='18,0,-10,0' Visibility='Collapsed' />
                  <ContentPresenter ContentSource='Header' VerticalAlignment='Center' />
                </DockPanel>
              </Border>
              <ControlTemplate.Triggers>
                <Trigger Property='IsChecked' Value='True'><Setter TargetName='Tick' Property='Visibility' Value='Visible' /></Trigger>
                <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Row' Property='Background' Value='{DynamicResource Hover}' /></Trigger>
                <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Row' Property='Background' Value='Transparent' /><Setter Property='Opacity' Value='0.8' /></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
          </Setter.Value></Setter>
        </Style>
        """);
    private static readonly Style Line = (Style)XamlReader.Parse($$"""
        <Style {{Space}} TargetType='Separator'>
          <Setter Property='Template'><Setter.Value>
            <ControlTemplate TargetType='Separator'><Border Height='1' Margin='10,5' Background='#30FFFFFF' /></ControlTemplate>
          </Setter.Value></Setter>
        </Style>
        """);

    /// <summary>For a menu that is made for one use.</summary>
    public static ContextMenu Dress(ContextMenu menu, Settings settings)
    {
        Paint(menu, settings);
        GlassPane? glass = null;
        // A menu whose window goes with the one below it never says that it closed, so Divi looks as well.
        var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        watch.Tick += (_, _) => { if (!Shown(menu)) End(); };
        menu.Opened += (_, _) =>
        {
            End();
            if (!Shown(menu) || !new BoxLook(settings).Blurred) return;
            glass = GlassPane.Create();
            if (glass is null) return;
            watch.Start();
            Follow(menu, () => glass);
        };
        menu.Closed += (_, _) => End();
        void End()
        {
            watch.Stop();
            glass?.Dispose();
            glass = null;
        }
        return menu;
    }

    private static bool Shown(ContextMenu menu) => menu.IsOpen && PresentationSource.FromVisual(menu) is HwndSource { IsDisposed: false } source && IsWindowVisible(source.Handle);

    /// <summary>For a menu that stays: it follows the taskbar's theme.</summary>
    public static void DressAlways(ContextMenu menu, Settings settings)
    {
        Dress(menu, settings);
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Settings.TaskbarTransparency) or nameof(Settings.TaskbarLook) or nameof(Settings.TaskbarFull) or nameof(Settings.TaskbarBackground)) Paint(menu, settings);
        };
    }

    private static void Paint(ContextMenu menu, Settings settings)
    {
        var look = new BoxLook(settings);
        bool cut = look.Design == BoxDesign.Facet;
        var shape = cut ? PlateShape.Cut : PlateShape.Round;
        double radius = cut ? 14 : 16;
        var colours = new Grid { Opacity = 1 - look.Clear, Children = { new Plate { Fill = look.Fill, Shape = shape, Radius = radius } } };
        if (look.Clear <= 0 && !LightMode.Now) colours.Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Direction = 270, Opacity = 0.5, Color = Colors.Black };
        menu.Tag = new Grid { Children = { colours, new Plate { Edge = look.Edge ?? new Pen(BoxLook.Paint(0x38, 0xFFFFFF), 1), Shape = shape, Radius = radius } } };
        menu.Resources["Hover"] = look.Hover;
        menu.Resources["Corner"] = new CornerRadius(cut ? 4 : 10);
        menu.Resources[typeof(MenuItem)] = Item;
        menu.Resources[MenuItem.SeparatorStyleKey] = Line;
        menu.Template = Whole;
        menu.HasDropShadow = false;
        (menu.FontFamily, menu.FontSize, menu.Foreground) = (new("Segoe UI Variable Text, Segoe UI"), 13, Brushes.White);
        menu.HorizontalOffset = -Room + 2;
    }

    /// <summary>The glass comes together with the menu, which Windows fades in.</summary>
    private static void Follow(ContextMenu menu, Func<GlassPane?> glass)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        CompositionTarget.Rendering += Frame;
        Frame(null, EventArgs.Empty);
        void Frame(object? sender, EventArgs e)
        {
            double seen = Math.Min(1, clock.ElapsedMilliseconds / 160.0);
            if (seen >= 1 || !menu.IsOpen) CompositionTarget.Rendering -= Frame;
            if (!menu.IsOpen || glass() is not { } pane || menu.Tag is not FrameworkElement { ActualWidth: > 0 } back || PresentationSource.FromVisual(back) is not HwndSource source || !GetWindowRect(source.Handle, out var at)) return;
            var dpi = VisualTreeHelper.GetDpi(back);
            var box = back.TransformToAncestor(source.RootVisual).TransformBounds(new(0, 0, back.ActualWidth, back.ActualHeight));
            box.Scale(dpi.DpiScaleX, dpi.DpiScaleY);
            var plate = (Plate)((Grid)back).Children[1];
            pane.Place(source.Handle, new(at.Left, at.Top, at.Right - at.Left, at.Bottom - at.Top), [new(box, plate.Radius * dpi.DpiScaleX, plate.Shape == PlateShape.Cut, seen)]);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Box box);
}
