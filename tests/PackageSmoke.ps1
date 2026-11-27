# Run with 64-bit Windows PowerShell in a desktop session.
param(
    [string]$Archive = (Join-Path $PSScriptRoot '../artifacts/FieldAtlas-win-x64.zip'),
    [ValidateRange(30, 1200)][int]$TimeoutSeconds = 480
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.IO.Compression.FileSystem
if (-not ('FieldAtlasSmoke.WindowPlacement' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
namespace FieldAtlasSmoke {
    public static class WindowPlacement {
        [DllImport("user32.dll", SetLastError=true)]
        public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        private delegate bool EnumWindow(IntPtr hwnd, IntPtr data);
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindow callback, IntPtr data);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint id);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int capacity);
        public static IntPtr FindMainWindow(int processId) {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr hwnd, IntPtr data) {
                uint owner;
                GetWindowThreadProcessId(hwnd, out owner);
                if (owner != processId) return true;
                var title = new StringBuilder(128);
                GetWindowText(hwnd, title, title.Capacity);
                if (!title.ToString().StartsWith("Field Atlas", StringComparison.Ordinal)) return true;
                found = hwnd;
                return false;
            }, IntPtr.Zero);
            return found;
        }
    }
}
'@
}

function Find-Control($property, [string]$value) {
    $condition = [System.Windows.Automation.PropertyCondition]::new($property, $value)
    $control = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
    if ($null -eq $control) { throw "Package window is missing control '$value'." }
    return $control
}
function Set-Field([string]$id, [string]$value) {
    $field = Find-Control ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) $id
    $pattern = $field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $pattern.SetValue($value)
    if ($pattern.Current.Value -ne $value) { throw "Field '$id' rejected '$value'." }
}
function Invoke-Button([string]$name) {
    $control = Find-Control ([System.Windows.Automation.AutomationElement]::NameProperty) $name
    $control.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Wait-Text([string]$id, [string]$pattern) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    do {
        if ($process.HasExited) { throw "Field Atlas exited with code $($process.ExitCode)." }
        $control = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($null -ne $control) {
            $message = $control.Current.Name
            if ($id -eq 'Status' -and $message -match '^(Coverage|Detail) unavailable') { throw $message }
            if ($message -match $pattern) { return $message }
        }
        Start-Sleep -Milliseconds 200
    } while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw "Timed out waiting for '$pattern' in '$id'. Last text was '$message'."
}
function Assert-PackageModule([string]$name) {
    $process.Refresh()
    $module = $process.Modules | Where-Object ModuleName -EQ $name | Select-Object -First 1
    if ($null -eq $module -or $module.FileName -ne (Join-Path $appDirectory $name)) {
        throw "$name was not loaded from the extracted package."
    }
}

$zip = Get-Item -LiteralPath $Archive
$tempRoot = [IO.Path]::GetTempPath()
$testName = 'FieldAtlasSmoke-' + [guid]::NewGuid().ToString('N')
$testDirectory = New-Item -ItemType Directory -Path (Join-Path $tempRoot $testName)
$appDirectory = Join-Path $testDirectory.FullName 'package'
$process = $null
try {
    [IO.Compression.ZipFile]::ExtractToDirectory($zip.FullName, $appDirectory)
    $emptyDotnet = (New-Item -ItemType Directory -Path (Join-Path $testDirectory.FullName 'empty-dotnet')).FullName
    $launch = [Diagnostics.ProcessStartInfo]::new()
    $launch.FileName = Join-Path $appDirectory 'FieldAtlas.exe'
    $launch.WorkingDirectory = $appDirectory
    $launch.UseShellExecute = $false
    $launch.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $launch.EnvironmentVariables['DOTNET_ROOT'] = $emptyDotnet
    $launch.EnvironmentVariables['DOTNET_ROOT_X64'] = $emptyDotnet
    $launch.EnvironmentVariables['DOTNET_MULTILEVEL_LOOKUP'] = '0'
    $process = [Diagnostics.Process]::Start($launch)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ($process.HasExited) { throw "Field Atlas failed to launch (exit $($process.ExitCode))." }
        $hwnd = [FieldAtlasSmoke.WindowPlacement]::FindMainWindow($process.Id)
        if ($hwnd -ne [IntPtr]::Zero) { break }
        Start-Sleep -Milliseconds 100
    } while ($timer.Elapsed.TotalSeconds -lt 40)
    if ($hwnd -eq [IntPtr]::Zero) { throw 'The packaged app did not create its main window.' }
    # Keep its existing size and Z order, and never activate it.
    if (-not [FieldAtlasSmoke.WindowPlacement]::SetWindowPos($hwnd, [IntPtr]::Zero, -30000, -30000, 0, 0, 0x0055)) {
        throw 'Could not move the test window offscreen.'
    }
    $window = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
    if ($window.Current.ProcessId -ne $process.Id) { throw 'Unexpected test window owner.' }
    Assert-PackageModule 'coreclr.dll'
    Assert-PackageModule 'hostpolicy.dll'
    Write-Output "PASS extracted archive $($zip.Name) with empty DOTNET_ROOT and verified package-local runtime."
    foreach ($id in 'TxAddress','RxAddress') {
        $field = Find-Control ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) $id
        $null = $field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        $button = Find-Control ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) ($id + 'Find')
        $null = $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        Set-Field $id 'Boulder Public Library'
        if (-not $button.Current.IsEnabled) { throw "Find did not enable for $id." }
        Set-Field $id ''
    }
    Set-Field 'Lat' '43.6150'
    Set-Field 'Lon' '-116.2023'
    Set-Field 'Watts' '0'
    Invoke-Button 'Apply station settings'
    $validation = Wait-Text 'WattsError' 'Minimum.* W'
    $null = Wait-Text 'DraftStatus' 'Check highlighted fields'
    $null = Wait-Text 'AppliedSummary' '25 W'
    Write-Output "PASS input validation: $validation"

    Set-Field 'Watts' '50'
    Set-Field 'TxFt' '60'
    Set-Field 'RxFt' '8'
    Set-Field 'RxGain' '3'
    Set-Field 'RxLat' '43.62'
    Set-Field 'RxLon' '-116.11'
    Invoke-Button 'Apply station settings'
    $null = Wait-Text 'AppliedSummary' '50 W'
    $region = Wait-Text 'Status' '^[1-9].*regional estimates'
    Assert-PackageModule 'itm.dll'
    Write-Output "PASS Boise, Idaho (43.6150, -116.2023), 50 W, 60 ft TX, 8 ft RX, 3 dBi RX: $region"
    $reading = Wait-Text 'SelectedSignal' 'dBm$'
    Write-Output "PASS transmitter and receiver Find controls and receiver coordinate entry: $reading"

    foreach ($step in 1..3) { Invoke-Button 'Zoom in' }
    $detail = Wait-Text 'Status' '[1-9][\d,. ]* detailed estimates'
    Write-Output "PASS zoomed viewport: $detail"
} finally {
    if ($null -ne $process) {
        if (-not $process.HasExited) {
            $null = $process.CloseMainWindow()
            if (-not $process.WaitForExit(5000)) { $process.Kill(); $process.WaitForExit() }
        }
        $process.Dispose()
    }
    $expected = [IO.Path]::GetFullPath((Join-Path $tempRoot $testName))
    if ($testDirectory.FullName -eq $expected -and $testDirectory.Name -match '^FieldAtlasSmoke-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $testDirectory.FullName -Recurse -Force
    }
}
