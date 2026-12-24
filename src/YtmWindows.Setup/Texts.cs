using System.Globalization;

namespace YtmWindows.Setup;

/// <summary>
/// The texts of the installer. In code, because resource files for a second language would be a second file to download.
/// To add a language, give <see cref="Pick"/> another parameter: the compiler then finds every text that is missing.
/// </summary>
internal static class Texts
{
    private static readonly bool German = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de";

    private static string Pick(string en, string de) => German ? de : en;

    public static string Intro => Pick(
        "An unofficial app for YouTube Music, with a mini player, media keys, synced lyrics and three designs to choose from.",
        "Inoffizielle App für YouTube Music, mit Miniplayer, Medientasten, mitlaufenden Songtexten und drei Designs zur Auswahl.");
    public static string Install => Pick("Install", "Installieren");
    public static string Options => Pick("Options", "Optionen");
    public static string Folder => Pick("Folder", "Ordner");
    public static string Change => Pick("Change", "Ändern");
    public static string Desktop => Pick("Shortcut on the desktop", "Verknüpfung auf dem Desktop");
    public static string Footer(string version, double megabytes) => Pick(
        $"Version {version}, {megabytes:N0} MB. No administrator rights needed.",
        $"Version {version}, {megabytes:N0} MB. Nur für dein Konto, ohne Administratorrechte.");

    public static string UpdateTitle(string version) => Pick($"Update to {version}", $"Auf {version} aktualisieren");
    public static string UpdateIntro(string installed) => Pick(
        $"Version {installed} is installed on this computer. Your sign-in and settings are kept. If the app is open, it will be closed.",
        $"Auf diesem Computer ist Version {installed} installiert. Anmeldung und Einstellungen bleiben erhalten. Ist die App offen, wird sie geschlossen.");
    public static string Update => Pick("Update", "Aktualisieren");
    public static string RepairTitle => Pick("Already installed", "Schon installiert");
    public static string Reinstall => Pick("Install again", "Neu installieren");
    public static string OpenNow => Pick("Open the app", "App öffnen");

    public static string Installing => Pick("Installing", "Wird installiert");
    public static string InstallingHint => Pick(
        "Which of the three designs you like best is the first thing the app asks.",
        "Welches der drei Designs dir am besten gefällt, fragt dich die App gleich als Erstes.");
    public static string InstallingUpdateHint => Pick("This only takes a moment.", "Das dauert nur einen Moment.");

    public static string Done => Pick("Ready to go", "Alles bereit");
    public static string DoneHint => Pick(
        "Now pick a design and sign in with your Google account.",
        "Jetzt noch ein Design aussuchen und mit deinem Google-Konto anmelden.");
    public static string DoneUpdateHint(string version) => Pick($"Version {version} is installed.", $"Version {version} ist installiert.");
    public static string Start => Pick("Let's go", "Los geht's");

    public static string FailedTitle => Pick("That did not work", "Das hat nicht geklappt");
    public static string Failed(string? reason) => Pick(
        "The app could not be installed." + (reason is null ? "" : $" The reason given: {reason}"),
        "Die App konnte nicht installiert werden." + (reason is null ? "" : $" Gemeldeter Grund: {reason}"));
    public static string CannotStart(string reason) => Pick(
        $"The app is installed, but Windows cannot start it: {reason}",
        $"Die App ist installiert, aber Windows kann sie nicht starten: {reason}");
    public static string Retry => Pick("Try again", "Wiederholen");
    public static string ShowLog => Pick("Show log", "Protokoll");

    public static string FolderNotEmpty(string folder) => Pick(
        $"There are other files in {folder}. Choose another folder.",
        $"In {folder} liegen schon andere Dateien. Wähle einen anderen Ordner.");
    public static string FolderNotWritable(string folder) => Pick(
        $"Your account may not write to {folder}. Choose another folder.",
        $"In {folder} darf dein Konto nicht schreiben. Wähle einen anderen Ordner.");
    public static string NoSpace(string drive, long needed, long free) => Pick(
        $"There is not enough space on {drive}: {Megabytes(needed)} are needed, {Megabytes(free)} are free.",
        $"Auf {drive} ist nicht genug Platz: Nötig sind {Megabytes(needed)}, frei sind {Megabytes(free)}.");

    public static string UninstallTitle(string app) => Pick($"Uninstall {app}?", $"{app} deinstallieren?");
    public static string UninstallIntro => Pick(
        "The app and its shortcuts are removed. If it is open, it will be closed.",
        "Die App und ihre Verknüpfungen werden entfernt. Ist sie offen, wird sie geschlossen.");
    public static string DeleteData => Pick("Delete my data as well", "Auch meine Daten löschen");
    public static string DeleteDataHint(string folder) => Pick(
        $"Sign-in, settings and the downloaded yt-dlp:\n{folder}",
        $"Anmeldung, Einstellungen und das heruntergeladene yt-dlp:\n{folder}");
    public static string Uninstall => Pick("Uninstall", "Deinstallieren");
    public static string Cancel => Pick("Cancel", "Abbrechen");
    public static string Uninstalling => Pick("Uninstalling", "Wird deinstalliert");
    public static string Uninstalled => Pick("Uninstalled", "Deinstalliert");
    public static string UninstalledHint => Pick("The app is no longer on this computer.", "Die App ist nicht mehr auf diesem Computer.");
    public static string UninstalledDataKept => Pick(
        "The app is no longer on this computer. Your sign-in and settings are kept in case you install it again.",
        "Die App ist nicht mehr auf diesem Computer. Anmeldung und Einstellungen sind noch da, falls du sie wieder installierst.");
    public static string DataRemains(string folder) => Pick(
        $"The app is gone, but some of its data could not be deleted. You can delete the folder yourself: {folder}",
        $"Die App ist weg, aber ein Teil der Daten ließ sich nicht löschen. Du kannst den Ordner selbst löschen: {folder}");
    public static string UninstallFailed(string? reason) => Pick(
        "The app could not be uninstalled." + (reason is null ? "" : $" The reason given: {reason}"),
        "Die App konnte nicht deinstalliert werden." + (reason is null ? "" : $" Gemeldeter Grund: {reason}"));
    public static string NothingToUninstall(string folder) => Pick(
        $"The app is not installed in {folder}.", $"In {folder} ist die App nicht installiert.");

    public static string Minimize => Pick("Minimize", "Minimieren");
    public static string Close => Pick("Close", "Schließen");
    public static string DesignName(string design) => design switch
    {
        "Apple" => Pick("Floating", "Schwebend"),
        "Islands" => Pick("Islands", "Inseln"),
        _ => "YouTube Music",
    };

    private static string Megabytes(long bytes) => $"{Math.Ceiling(bytes / 1e6):N0} MB";
}
