using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace Divi;

/// <summary>The icon next to the Windows clock. A click opens the Divi app, a right click its menu.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _icon = new() { Text = "Divi" };
    private readonly ContextMenu _menu = new() { Placement = PlacementMode.MousePoint };

    public TrayIcon(MainWindow island, Settings settings)
    {
        using (var picture = Application.GetResourceStream(new Uri("Assets/Divi.ico", UriKind.Relative))!.Stream)
            _icon.Icon = new System.Drawing.Icon(picture, System.Windows.Forms.SystemInformation.SmallIconSize);

        var open = new MenuItem { Header = "Open Divi", FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => island.OpenSettings();
        var autoHide = new MenuItem { Header = "Auto-hide the island", IsCheckable = true };
        autoHide.SetBinding(MenuItem.IsCheckedProperty, new Binding(nameof(Settings.AutoHide)) { Source = settings });
        var quit = new MenuItem { Header = "Quit Divi" };
        quit.Click += (_, _) => island.Close();
        foreach (var item in new Control[] { open, autoHide, new Separator(), quit }) _menu.Items.Add(item);
        MenuLook.DressAlways(_menu, settings);
        _menu.Opened += (_, _) =>
        {
            // Without focus, the menu would not close when clicking elsewhere.
            if (PresentationSource.FromVisual(_menu) is System.Windows.Interop.HwndSource source) Native.SetForegroundWindow(source.Handle);
        };

        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left) island.OpenSettings();
            else if (e.Button == System.Windows.Forms.MouseButtons.Right) _menu.IsOpen = true;
        };
        _icon.BalloonTipClicked += (_, _) => island.OpenUpdates();
        _icon.Visible = true;
    }

    /// <summary>A Windows notification, for when the island is switched off. A click opens the Updates page.</summary>
    public void Say(string title, string text) =>
        _icon.ShowBalloonTip(8000, title, text, System.Windows.Forms.ToolTipIcon.None);

    public void Dispose()
    {
        _icon.Visible = false; // Or Windows keeps showing it until the mouse passes over.
        _icon.Dispose();
    }
}
