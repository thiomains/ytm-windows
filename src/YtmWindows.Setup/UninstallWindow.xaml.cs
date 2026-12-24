using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;

namespace YtmWindows.Setup;

/// <summary>Asks whether the data should go, too, removes the app and says when it is done.</summary>
public partial class UninstallWindow : Window
{
    private enum Step { Ask, Removing, Done, Failed }

    private readonly string _folder;
    private Step _step;

    /// <param name="folder">Of the installation, with Update.exe in it.</param>
    public UninstallWindow(string folder)
    {
        InitializeComponent();
        _folder = folder;
        Title = Texts.UninstallTitle(Package.Title);
        DataBox.Content = Texts.DeleteData;
        DataHint.Text = Texts.DeleteDataHint(Uninstaller.DataFolder);
        AutomationProperties.SetHelpText(DataBox, DataHint.Text);
        AutomationProperties.SetName(CloseButton, Texts.Close);
        if (IsInstalled) Show(Step.Ask);
        else Show(Step.Failed, Texts.NothingToUninstall(folder));
    }

    private bool IsInstalled => InstallTarget.Inspect(_folder, Package.Id).State == TargetState.Installed;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowLook.RoundCorners(this);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_step == Step.Removing) e.Cancel = true;
        base.OnClosing(e);
    }

    private void Show(Step step, string? text = null)
    {
        _step = step;
        TitleText.Text = step switch
        {
            Step.Ask => Texts.UninstallTitle(Package.Title),
            Step.Removing => Texts.Uninstalling,
            Step.Done => Texts.Uninstalled,
            _ => Texts.FailedTitle,
        };
        IntroText.Text = step switch
        {
            Step.Ask => Texts.UninstallIntro,
            Step.Removing => Texts.InstallingUpdateHint,
            _ => text,
        };
        MainButton.Content = step switch
        {
            Step.Ask => Texts.Uninstall,
            Step.Failed when IsInstalled => Texts.Retry,
            _ => Texts.Close,
        };
        SideButton.Content = step == Step.Failed ? Texts.ShowLog : Texts.Cancel;
        SideButton.Visibility = WindowLook.Visible(step == Step.Ask || (step == Step.Failed && IsInstalled));
        DataPanel.Visibility = WindowLook.Visible(step == Step.Ask && Directory.Exists(Uninstaller.DataFolder));
        Progress.Visibility = WindowLook.Visible(step == Step.Removing);
        Progress.IsIndeterminate = step == Step.Removing;
        Buttons.Visibility = WindowLook.Visible(step != Step.Removing);
        CloseButton.IsEnabled = step != Step.Removing;
        if (step != Step.Removing) MainButton.Focus();
        WindowLook.FadeIn(Page);
    }

    private async void Main_Click(object sender, RoutedEventArgs e)
    {
        if (_step == Step.Done || !IsInstalled)
        {
            Close();
            return;
        }
        var deleteData = DataBox.IsChecked == true && Directory.Exists(Uninstaller.DataFolder);
        Show(Step.Removing);
        try
        {
            var complete = await Uninstaller.RunAsync(_folder, deleteData);
            Show(Step.Done, !complete ? Texts.DataRemains(Uninstaller.DataFolder)
                : Directory.Exists(Uninstaller.DataFolder) ? Texts.UninstalledDataKept : Texts.UninstalledHint);
        }
        catch (InstallException ex) { Show(Step.Failed, ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Show(Step.Failed, Texts.UninstallFailed(ex.Message));
        }
    }

    private void Side_Click(object sender, RoutedEventArgs e)
    {
        if (_step == Step.Failed) Installer.ShowLog();
        else Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
