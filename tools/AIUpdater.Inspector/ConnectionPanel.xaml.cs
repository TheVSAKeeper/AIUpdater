using KeepShell.Mcp;
using KeepShell.Services.Platform;
using System.Windows;
using System.Windows.Controls;

namespace AIUpdater.Inspector;

public partial class ConnectionPanel : UserControl
{
    private readonly McpPreferences _preferences;
    private readonly IClipboardService _clipboard;

    internal ConnectionPanel(McpServerHost server, McpPreferences preferences, IClipboardService clipboard)
    {
        InitializeComponent();
        _preferences = preferences;
        _clipboard = clipboard;
        DataContext = server;
    }

    private void CopyToken(object sender, RoutedEventArgs e)
    {
        Result.Text = _clipboard.TrySetText(_preferences.EffectiveToken)
            ? "Токен скопирован. Он действует до закрытия окна."
            : "Буфер обмена занят. Попробуйте ещё раз.";
    }
}
