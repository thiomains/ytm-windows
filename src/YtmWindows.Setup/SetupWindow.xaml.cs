using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace YtmWindows.Setup;

/// <summary>One window, four pages: what is going to happen, progress, done, or what went wrong.</summary>
public partial class SetupWindow : Window
{
    private enum Step { Start, Installing, Done, Failed }

    private static readonly string[] Designs = ["YouTube", "Apple", "Islands"];

    private readonly DispatcherTimer _show = new() { Interval = TimeSpan.FromSeconds(4) };
    private InstallTarget _target = Installer.FindTarget();
    private Step _step;
    private int _design;

    // Read once: afterwards the new version is the installed one
    private readonly string? _installed;

    public SetupWindow()
    {
        InitializeComponent();
        Title = $"{Package.Title} Setup";
        _installed = _target.InstalledVersion;
        FolderLabel.Text = Texts.Folder;
        FolderButton.Content = Texts.Change;
        DesktopBox.Content = Texts.Desktop;
        // An update keeps what the user did with the shortcut
        DesktopBox.IsChecked = _installed is null || Installer.HasDesktopShortcut;
        FooterText.Text = Texts.Footer(Package.Version, Package.UnpackedBytes / 1e6);
        AutomationProperties.SetName(MinimizeButton, Texts.Minimize);
        AutomationProperties.SetName(CloseButton, Texts.Close);
        ShowFolder();

        ShowDesign(0);
        _show.Tick += (_, _) => ShowDesign((_design + 1) % Designs.Length);
        if (SystemParameters.ClientAreaAnimation) _show.Start();
        Show(Step.Start);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowLook.RoundCorners(this);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Velopack cannot be stopped halfway, and it takes a few seconds only
        if (_step == Step.Installing) e.Cancel = true;
        base.OnClosing(e);
    }

    private void Show(Step step, string? error = null)
    {
        _step = step;
        var isUpdate = _installed is not null;
        var isRepair = _installed == Package.Version;
        (TitleText.Text, IntroText.Text) = step switch
        {
            Step.Start when isRepair => (Texts.RepairTitle, Texts.UpdateIntro(_installed!)),
            Step.Start when isUpdate => (Texts.UpdateTitle(Package.Version), Texts.UpdateIntro(_installed!)),
            Step.Start => (Package.Title, Texts.Intro),
            Step.Installing => (Texts.Installing, isUpdate ? Texts.InstallingUpdateHint : Texts.InstallingHint),
            Step.Done => (Texts.Done, isUpdate ? Texts.DoneUpdateHint(Package.Version) : Texts.DoneHint),
            _ => (Texts.FailedTitle, error),
        };
        MainButton.Content = step switch
        {
            Step.Start => isRepair ? Texts.Reinstall : isUpdate ? Texts.Update : Texts.Install,
            Step.Done => isUpdate ? Texts.OpenNow : Texts.Start,
            _ => Texts.Retry,
        };
        SideButton.Content = step == Step.Failed ? Texts.ShowLog : isRepair ? Texts.OpenNow : Texts.Options;
        SideButton.Visibility = WindowLook.Visible(step == Step.Failed || (step == Step.Start && (!isUpdate || isRepair)));
        OptionsPanel.Visibility = Visibility.Collapsed;
        ErrorText.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = WindowLook.Visible(step == Step.Installing);
        Buttons.Visibility = WindowLook.Visible(step != Step.Installing);
        FooterText.Visibility = WindowLook.Visible(step == Step.Start);
        CloseButton.IsEnabled = step != Step.Installing;
        TaskbarItemInfo.ProgressState = step switch
        {
            Step.Installing => TaskbarItemProgressState.Normal,
            Step.Failed => TaskbarItemProgressState.Error,
            _ => TaskbarItemProgressState.None,
        };
        if (step != Step.Installing) MainButton.Focus();
        WindowLook.FadeIn(Page);
    }

    private async void Main_Click(object sender, RoutedEventArgs e)
    {
        if (_step == Step.Done)
        {
            OpenApp();
            return;
        }
        SetProgress(0);
        Show(Step.Installing);
        try
        {
            await Installer.RunAsync(_target, DesktopBox.IsChecked == true, new Progress<double>(SetProgress));
            Show(Step.Done);
        }
        catch (InstallException ex) when (ex.IsAboutFolder && _installed is null)
        {
            Show(Step.Start);
            OptionsPanel.Visibility = Visibility.Visible;
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
        catch (InstallException ex) { Show(Step.Failed, ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Show(Step.Failed, Texts.Failed(ex.Message));
        }
    }

    private void Side_Click(object sender, RoutedEventArgs e)
    {
        if (_step == Step.Failed) Installer.ShowLog();
        else if (_installed is not null) OpenApp();
        else OptionsPanel.Visibility = WindowLook.Visible(OptionsPanel.Visibility != Visibility.Visible);
    }

    private void OpenApp()
    {
        try
        {
            Installer.StartApp(_target.Folder);
            Close();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException) { Show(Step.Failed, Texts.CannotStart(ex.Message)); }
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        // The folder itself does not exist yet
        var start = Path.GetDirectoryName(_target.Folder) ?? _target.Folder;
        if (FolderDialog.Show(new WindowInteropHelper(this).Handle, start) is not { } chosen) return;
        _target = InstallTarget.InsideOf(chosen, Package.Id);
        ErrorText.Text = _target.CanInstall ? "" : Texts.FolderNotEmpty(_target.Folder);
        ErrorText.Visibility = WindowLook.Visible(!_target.CanInstall);
        ShowFolder();
    }

    private void ShowFolder() => FolderText.Text = _target.Folder;

    private void SetProgress(double value)
    {
        // Reports come from another thread, the last of them possibly after the end
        if (value > 0 && (_step != Step.Installing || value < Progress.Value)) return;
        TaskbarItemInfo.ProgressValue = value;
        PercentText.Text = $"{Math.Floor(value * 100):0} %";
        Progress.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty,
            value > 0 && SystemParameters.ClientAreaAnimation ? new DoubleAnimation(value, TimeSpan.FromMilliseconds(200)) : null);
        if (value <= 0 || !SystemParameters.ClientAreaAnimation) Progress.Value = value;
    }

    /// <summary>Fades to the picture of a design. The one behind stays, so that the background never shines through.</summary>
    private void ShowDesign(int index)
    {
        _design = index;
        var uri = new Uri($"pack://application:,,,/YtmWindowsSetup;component/Designs/{Designs[index]}.jpg");
        PictureBack.Background = PictureFront.Background;
        PictureFront.Background = new ImageBrush(new BitmapImage(uri)) { Stretch = Stretch.UniformToFill };
        DesignLabel.Text = $"Design: {Texts.DesignName(Designs[index])}";
        var duration = PictureBack.Background is null ? 0 : 700;
        WindowLook.FadeIn(PictureFront, duration);
        WindowLook.FadeIn(DesignLabel, duration);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
