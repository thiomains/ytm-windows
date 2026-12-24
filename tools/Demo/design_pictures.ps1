# Takes the pictures of the designs that the first-run setup and the installer show, in demo mode.
# Run it again when a design changes:
#
#   python tools/Demo/make_demo.py artifacts/demo
#   dotnet build YtmWindows.slnx
#   powershell -File tools/Demo/design_pictures.ps1
#
# The window opens behind all others and plays silence. Needs Windows PowerShell or PowerShell 7 on Windows.
param(
    [string]$App,
    [string]$Demo,
    [string]$Out,
    [string[]]$Designs = @("YouTube", "Islands", "Apple"),
    [string]$Song = "Paper Planes Home",
    # Of the window: as small as it gets with the side bar of every design unfolded
    [int]$WindowWidth = 1240,
    [int]$WindowHeight = 806,
    [int]$Width = 1240
)
$ErrorActionPreference = "Stop"
$root = Split-Path (Split-Path $PSScriptRoot) # not for defaults above: Windows PowerShell leaves it empty there
if (-not $App) { $App = "$root\src\YtmWindows.App\bin\x64\Debug\net10.0-windows10.0.22621.0\win-x64\YtmWindows.exe" }
if (-not $Demo) { $Demo = "$root\artifacts\demo" }
if (-not $Out) { $Out = "$root\src\YtmWindows.App\Assets\Designs" }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type -Namespace Win -Name Api -MemberDefinition @"
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
[DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
[DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
"@
[Win.Api]::SetThreadDpiAwarenessContext(-4) | Out-Null # real pixels on every screen
$automation = [System.Windows.Automation.AutomationElement]
$App = (Resolve-Path $App).Path
$Demo = (Resolve-Path $Demo).Path
$Out = (New-Item -ItemType Directory -Force $Out).FullName

function Invoke-ByName($window, [string]$name) {
    $condition = New-Object System.Windows.Automation.PropertyCondition($automation::IsInvokePatternAvailableProperty, $true)
    foreach ($element in $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)) {
        if ($element.Current.Name -like "$name*") {
            $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            return $true
        }
    }
    return $false
}

foreach ($design in $Designs) {
    $data = Join-Path ([System.IO.Path]::GetTempPath()) "ytm-pictures-$design"
    New-Item -ItemType Directory -Force $data | Out-Null
    [System.IO.File]::WriteAllText("$data\settings.json", "{ ""Design"": ""$design"", ""UiLanguage"": ""en-US"", ""Volume"": 0 }")
    $shot = "$data\shot.png"
    if (Test-Path $shot) { Remove-Item $shot }

    $env:YTM_DEMO = $Demo; $env:YTM_DATA_DIR = $data; $env:YTM_SNAPSHOT = $shot
    $process = Start-Process $App -PassThru
    $env:YTM_DEMO = $env:YTM_DATA_DIR = $env:YTM_SNAPSHOT = $null
    try {
        $started = $false
        for ($i = 0; $i -lt 40 -and -not $started; $i++) {
            Start-Sleep -Milliseconds 500
            $process.Refresh()
            if ($process.MainWindowHandle -eq 0) { continue }
            $started = Invoke-ByName $automation::FromHandle($process.MainWindowHandle) $Song
        }
        if (-not $started) { throw "$design`: '$Song' did not show up" }
        $scale = [Win.Api]::GetDpiForWindow($process.MainWindowHandle) / 96
        # SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE
        [Win.Api]::SetWindowPos($process.MainWindowHandle, 0, 0, 0, $WindowWidth * $scale, $WindowHeight * $scale, 0x16) | Out-Null
        # Until the song plays; after that the colours of the cover still move in
        for ($i = 0; -not (Select-String "$data\log.txt" -Pattern "MediaOpened" -Quiet); $i++) {
            if ($i -ge 40) { throw "$design`: the song does not play" }
            Start-Sleep -Milliseconds 500
        }
        Start-Sleep -Seconds 4
        Remove-Item $shot -ErrorAction SilentlyContinue
        while (-not (Test-Path $shot)) { Start-Sleep -Milliseconds 200 }
        Start-Sleep -Milliseconds 300

        $picture = [System.Drawing.Image]::FromFile($shot)
        $height = [int][Math]::Round($Width * $picture.Height / $picture.Width)
        $small = New-Object System.Drawing.Bitmap $Width, $height
        $graphics = [System.Drawing.Graphics]::FromImage($small)
        $graphics.InterpolationMode = "HighQualityBicubic"
        $graphics.PixelOffsetMode = "HighQuality"
        # A little beyond the edge, or the resampling leaves a pale line there
        $graphics.DrawImage($picture, -1, -1, $Width + 2, $height + 2)
        $codec = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq "image/jpeg"
        $quality = New-Object System.Drawing.Imaging.EncoderParameters 1
        $quality.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality), 88L
        $small.Save("$Out\$design.jpg", $codec, $quality)
        $graphics.Dispose(); $small.Dispose(); $picture.Dispose()
        "$design`: $([int]((Get-Item "$Out\$design.jpg").Length / 1KB)) KB, $Width x $height"
    }
    finally {
        if (-not $process.HasExited) { Stop-Process -Id $process.Id; $process.WaitForExit() }
        Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
    }
}
