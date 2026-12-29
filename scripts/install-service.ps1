<#
.SYNOPSIS
Installs DataRelay as a Windows service, or updates the one installed.

.DESCRIPTION
Puts the program under Program Files, where only administrators can change
it, registers its event log source and creates the service: under a virtual
account of its own, started with the machine and again after a crash. Then it
starts the service and shows what DataRelay logged.

When the service is already there only its program is replaced: its settings,
its account and its data stay as they are. The new program is copied while the
old one still runs, so the service is stopped only for the time of two renames.
The old program is kept beside the new one, in a folder ending in .previous,
until the next update.

It needs the ASP.NET Core Runtime 11 (x64) and a PowerShell opened as
administrator. Before 1.0.0 an update may ask for something to be done: read
CHANGELOG.md first.

.EXAMPLE
powershell -ExecutionPolicy Bypass -File .\install-service.ps1

.EXAMPLE
.\install-service.ps1 -Program C:\build\publish
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    # The folder dotnet publish wrote; by default the one beside this script.
    [string] $Program
)

$ErrorActionPreference = 'Stop'
$name = 'DataRelay'

# Not a default in param(): Windows PowerShell leaves $PSScriptRoot empty
# there when a script is started with -File.
if (-not $Program) { $Program = Join-Path $PSScriptRoot 'program' }

$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script in a PowerShell opened as administrator.'
}

$executable = Join-Path $Program 'DataRelay.exe'
if (-not (Test-Path -LiteralPath $executable)) {
    throw "There is no DataRelay.exe in $Program."
}

# Started before anything is touched: without the runtime it needs, .NET's own
# message says which one is missing and where to download it.
$version = & $executable --version
if ($LASTEXITCODE -ne 0) {
    throw 'DataRelay does not start on this computer, and the lines above say why. It needs the ASP.NET Core Runtime 11 (x64): https://dotnet.microsoft.com/download/dotnet/11.0. Nothing was changed.'
}

$service = Get-CimInstance Win32_Service -Filter "Name='$name'"
$folder = Join-Path $env:ProgramFiles $name
if ($service) {
    $installed = if ($service.PathName -match '^"([^"]+)"') { $Matches[1] } else { ($service.PathName -split ' ')[0] }
    $folder = Split-Path $installed
}
$next = "$folder.new"
$previous = "$folder.previous"

if ($service) {
    Write-Host "Service: $name, already there, keeps its settings and its data"
} else {
    Write-Host "Service: $name, to create, under the account NT SERVICE\$name"
}
Write-Host "Program: $folder, to become DataRelay $version"
if (-not $PSCmdlet.ShouldProcess($name, "Install DataRelay $version")) {
    exit 1
}

function Invoke-ServiceControl {
    $said = sc.exe @args
    if ($LASTEXITCODE -ne 0) { throw "sc.exe $args failed: $said" }
}

# A copy cut short by an earlier run is worth nothing.
if (Test-Path -LiteralPath $next) { Remove-Item -LiteralPath $next -Recurse -Force }
Copy-Item -LiteralPath $Program -Destination $next -Recurse
# Windows marks what comes from the Internet, and would then refuse the
# scripts among these files; whoever runs this one has chosen to trust them.
Get-ChildItem -LiteralPath $next -Recurse -File | Unblock-File
# Program Files gives whoever makes a file full control of it, also when not
# running as administrator: the files go to the administrators' group, and
# their permissions are worked out again from the folder above.
foreach ($change in @('/setowner', '*S-1-5-32-544'), @('/reset')) {
    $said = icacls.exe $next @change /T /Q
    if ($LASTEXITCODE -ne 0) { throw "icacls $change failed on ${next}: $said" }
}

if (Test-Path -LiteralPath $previous) { Remove-Item -LiteralPath $previous -Recurse -Force }

$wasRunning = $service -and $service.State -ne 'Stopped'
if ($wasRunning) {
    Write-Host "Stopping $name (runs in flight may take up to 75 seconds to answer)..."
    Stop-Service -Name $name
}

$replaces = Test-Path -LiteralPath $folder
try {
    if ($replaces) { Rename-Item -LiteralPath $folder -NewName (Split-Path $previous -Leaf) }
    Rename-Item -LiteralPath $next -NewName (Split-Path $folder -Leaf)
} catch {
    # The plant goes on with the old program, back in its place.
    $reason = $_
    if ($replaces -and -not (Test-Path -LiteralPath $folder)) {
        Rename-Item -LiteralPath $previous -NewName (Split-Path $folder -Leaf)
    }
    if ($wasRunning) { Start-Service -Name $name }
    Remove-Item -LiteralPath $next -Recurse -Force -ErrorAction SilentlyContinue
    throw "The program in $folder was not replaced: $reason"
}

# Only an administrator can create a source, and without it the service logs
# nothing.
if (-not [Diagnostics.EventLog]::SourceExists($name)) {
    [Diagnostics.EventLog]::CreateEventSource($name, 'Application')
}

if (-not $service) {
    New-Service -Name $name -DisplayName $name -BinaryPathName "`"$folder\DataRelay.exe`"" -StartupType Automatic | Out-Null
    try {
        Invoke-ServiceControl config $name obj= "NT SERVICE\$name" start= delayed-auto
        Invoke-ServiceControl failure $name reset= 86400 actions= restart/10000/restart/10000/restart/60000
        # Restarted also when it stops by itself with an error code, as it does
        # to put a restored snapshot in place.
        Invoke-ServiceControl failureflag $name 1
    } catch {
        # Left half made, it would run as the system's own account, and the next
        # run of this script would take it for one already set up.
        sc.exe delete $name | Out-Null
        throw
    }
}

if ($service -and -not $wasRunning) {
    Write-Host "DataRelay $version is installed. The service was stopped, and stays so: Start-Service $name"
    exit 0
}

# A setting DataRelay cannot use may stop it before Windows calls it started,
# or just after: it is watched for a while, and either way its log says why.
$started = Get-Date
$running = $true
try { Start-Service -Name $name } catch { $running = $false }
for ($i = 0; $running -and $i -lt 30; $i++) {
    Start-Sleep -Milliseconds 500
    $running = (Get-Service -Name $name).Status -eq 'Running'
}

# The log's own first lines (category and number) are left out.
if (-not $running) { Start-Sleep -Seconds 2 }
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = $name; StartTime = $started } -ErrorAction SilentlyContinue |
    Where-Object { $_.Message -match 'Category: DataRelay\s' } |
    Sort-Object RecordId |
    ForEach-Object { Write-Host ("  " + ($_.Message -replace '(?s)^.*?EventId: \d+\s*', '').Trim()) }

if (-not $running) {
    throw "DataRelay $version is installed but did not stay running: the lines above, from the Application event log, say why."
}
Write-Host "DataRelay $version is installed and running."
exit 0
