using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

/// <summary>The part of a notice that folds out: more text, and a button that copies what is needed from it.</summary>
public sealed partial class NoticeDetails : UserControl
{
    private string _copy = "";

    public NoticeDetails()
    {
        InitializeComponent();
        Box.Expanding += (_, _) => Opened?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The user is reading; the notice should not disappear now.</summary>
    public event EventHandler? Opened;

    /// <summary>Set for notices that go away once something is installed; adds a button to look again.</summary>
    public event EventHandler? CheckAgain;

    /// <summary>Shows new text, folded in again.</summary>
    /// <param name="copyLabel">What the copy button says, e.g. "Copy command".</param>
    /// <param name="copy">What it copies; the whole text if null.</param>
    public void Show(string text, string copyLabel, string? copy = null)
    {
        Box.IsExpanded = false;
        Body.Text = text;
        CopyButton.Content = copyLabel;
        _copy = copy ?? text;
        CheckButton.Visibility = Ui.Visible(CheckAgain is not null);
    }

    public void FoldIn() => Box.IsExpanded = false;

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var data = new DataPackage();
        data.SetText(_copy);
        Clipboard.SetContent(data);
        CopyButton.Content = Loc.Get("Notice_Copied");
    }

    private void Check_Click(object sender, RoutedEventArgs e) => CheckAgain?.Invoke(this, EventArgs.Empty);
}
